// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Robotics step 8 (plan 469): what servos, rotors and the KAL cost per physics step, on the install's own robotics crafts and on larger crafts built here from install parts (a 600-part craft with a chain of 20 hinges
/// between its pod and the rest, a craft with 8 rotors of 24 blades). Every timing is an A/B against the same craft with its robotic states removed (the cost of the craft before robotics), run in interleaved blocks so a warm-up or a
/// slow patch of the machine hits both alike; the zero-work and cache checks are exact. Numbers are printed; the asserts are loose ceilings because a wall-clock budget is not a unit test. Everything returns early without an install;
/// the 600-part cases need the benchmark craft's path in <c>PERIAPSIS_BENCH_CRAFT</c> (the file is never in the repository).
/// </summary>
[Trait("Tier", "Install")]
public class RoboticsPerf469Tests
{
    private readonly ITestOutputHelper _out;
    public RoboticsPerf469Tests(ITestOutputHelper o) => _out = o;

    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    private static string ShipsFolder(string root) => Path.Combine(root, "GameData", "SquadExpansion", "Serenity", "Ships", "SPH");

    private static DemoFreePlaySession Fly(string craftPath)
    {
        var request = new FlightSessionRequest { InstallRoot = Root!, ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craftPath, SpawnOnPad = true, AltitudeMetres = 5_000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        for (var i = 0; i < 10; i++)
            s.Step(1.0 / 60);
        return s;
    }

    private static string TempCraft(string text, out string dir)
    {
        dir = Path.Combine(TestTemp.Root, "periapsis-469-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "built.craft");
        File.WriteAllText(path, text);
        return path;
    }

    // ── What a craft holds ────────────────────────────────────────────────────────────

    private sealed record Inventory(List<string> Servos, List<string> Rotors, List<string> Kals);

    private static Inventory Count(DemoFreePlaySession s)
    {
        var inv = new Inventory(new List<string>(), new List<string>(), new List<string>());
        foreach (var p in s.World.Vessels[P].AssemblyParts!)
        {
            if (s.ServoParts.TryGet(p.PartName, out _))
                inv.Servos.Add(p.PartInstanceId);
            else if (s.ServoParts.TryGetRotor(p.PartName, out _))
                inv.Rotors.Add(p.PartInstanceId);
            if (s.IsKalPart(p.PartName))
                inv.Kals.Add(p.PartInstanceId);
        }
        return inv;
    }

    /// <summary>Points every servo at the far end of its travel (or back at the near end), so the joints keep moving over a reading.</summary>
    private static void FlipServos(DemoFreePlaySession s, Inventory inv, int round)
    {
        foreach (var id in inv.Servos)
        {
            if (!s.TryGetServoState(P, id, out _, out var part))
                continue;
            var target = round % 2 == 0 ? part.Spec.TraverseMax : part.Spec.TraverseMin;
            Assert.Null(s.ChangeServoSettings(P, id, r => r with { Target = target }));
        }
    }

    private static void SpinRotors(DemoFreePlaySession s, Inventory inv, double share)
    {
        foreach (var id in inv.Rotors)
        {
            if (!s.TryGetServoState(P, id, out _, out var part))
                continue;
            var rpm = (part.Spec.RpmLimit ?? part.Spec.TraverseMax) * share;
            Assert.Null(s.ChangeServoSettings(P, id, r => r with { Target = rpm }));
        }
    }

    private static void PlayKals(DemoFreePlaySession s, Inventory inv)
    {
        foreach (var id in inv.Kals)
        {
            Assert.Null(s.ExecuteAction(P, id, DemoFreePlaySession.ActionKalLoopRepeat));
            Assert.Null(s.ExecuteAction(P, id, DemoFreePlaySession.ActionKalPlayForward));
        }
    }

    // ── Timing ────────────────────────────────────────────────────────────────────────

    private sealed record Reading(double LiveMs, double BareMs, double LiveWorstMs, double LiveKiBPerStep, double BareKiBPerStep);

    /// <summary>Steps both sessions in interleaved blocks and returns the mean step cost of each (the hook runs on the live one before each block).</summary>
    private static Reading Compare(DemoFreePlaySession live, DemoFreePlaySession bare, Action<int>? hook, int blocks = 8, int perBlock = 25)
    {
        for (var i = 0; i < 40; i++)
        {
            live.Step(1.0 / 60);
            bare.Step(1.0 / 60);
        }
        double liveMs = 0, bareMs = 0, worst = 0;
        long liveBytes = 0, bareBytes = 0;
        var sw = new Stopwatch();
        for (var b = 0; b < blocks; b++)
        {
            hook?.Invoke(b);
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < perBlock; i++)
            {
                sw.Restart();
                live.Step(1.0 / 60);
                var ms = sw.Elapsed.TotalMilliseconds;
                liveMs += ms;
                worst = System.Math.Max(worst, ms);
            }
            liveBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
            bytes = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            for (var i = 0; i < perBlock; i++)
                bare.Step(1.0 / 60);
            bareMs += sw.Elapsed.TotalMilliseconds;
            bareBytes += GC.GetAllocatedBytesForCurrentThread() - bytes;
        }
        var n = blocks * perBlock;
        return new Reading(liveMs / n, bareMs / n, worst, liveBytes / 1024.0 / n, bareBytes / 1024.0 / n);
    }

    /// <summary>Steps one session under the frame profiler and prints its largest scopes per step (the robotics ones, <c>rob.*</c>, first).</summary>
    private Dictionary<string, double> Profile(string label, DemoFreePlaySession s, Action<int>? hook, bool allocations = false, int blocks = 6, int perBlock = 25, bool verbose = true)
    {
        // A warm-up first: the first steps of a changed regime compile and fill caches.
        for (var i = 0; i < 20; i++)
            s.Step(1.0 / 60);
        Periapsis.Sim.Diagnostics.FrameProfiler.Disable();
        Periapsis.Sim.Diagnostics.FrameProfiler.Enable(allocations);
        try
        {
            for (var b = 0; b < blocks; b++)
            {
                hook?.Invoke(b);
                for (var i = 0; i < perBlock; i++)
                    s.Step(1.0 / 60);
            }
            var report = Periapsis.Sim.Diagnostics.FrameProfiler.ReportCumulative();
            var steps = report.TryGetValue("sim.stepcore", out var core) ? core[1] : blocks * perBlock;
            var unit = allocations ? "KiB" : "ms";
            var lines = report.Where(p => !p.Key.StartsWith("alloc.", StringComparison.Ordinal) && !p.Key.StartsWith("engine.", StringComparison.Ordinal)).Take(allocations ? 24 : 48)
                .Select(p => string.Format(Ci, "{0} {1:0.000}", p.Key, p.Value[0] / steps));
            if (verbose)
                _out.WriteLine($"profile {label} ({unit} per step over {steps:0} steps): " + string.Join(", ", lines));
            var rob = report.Where(p => p.Key.StartsWith("rob.", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value[0] / steps);
            _out.WriteLine("  robotics scopes: " + string.Join(", ", rob.Select(p => string.Format(Ci, "{0} {1:0.000}", p.Key, p.Value))));            return report.ToDictionary(p => p.Key, p => p.Value[0] / steps);
        }
        finally
        {
            Periapsis.Sim.Diagnostics.FrameProfiler.Disable();
        }
    }

    /// <summary>What the robotics code of the three top-level steps (KAL, servos, rotors) costs per step, from a <see cref="Profile"/>.</summary>
    private static double RoboticsMs(Dictionary<string, double> profile) =>
        profile.GetValueOrDefault("rob.kals") + profile.GetValueOrDefault("rob.servos") + profile.GetValueOrDefault("rob.rotors");

    /// <summary>Gives every servo and rotor of the craft a state at its own settings (a craft keeps none until something changes one): what a craft with servos the player has touched carries.</summary>
    private static void CreateStates(DemoFreePlaySession s, Inventory inv)
    {
        foreach (var id in inv.Servos.Concat(inv.Rotors))
            Assert.Null(s.ChangeServoSettings(P, id, r => r));
    }

    private static double MillisPerCall(int calls, Action once)
    {
        for (var i = 0; i < 3; i++)
            once();
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < calls; i++)
            once();
        return sw.Elapsed.TotalMilliseconds / calls;
    }

    private void Print(string craft, string scenario, Reading r) =>
        _out.WriteLine(string.Format(Ci, "{0,-28} {1,-22} step {2,7:0.000} ms vs {3,7:0.000} bare, +{4,6:0.000} ms, worst {5,7:0.000} ms, alloc {6,7:0.0} vs {7,7:0.0} KiB/step", craft, scenario, r.LiveMs, r.BareMs, r.LiveMs - r.BareMs, r.LiveWorstMs, r.LiveKiBPerStep, r.BareKiBPerStep));

    /// <summary>The same craft with its robotic states removed: what a step cost before robotics (nothing steps a servo, a rotor or a KAL without a state).</summary>
    private static DemoFreePlaySession Bare(string craft)
    {
        var s = Fly(craft);
        s.World.SetServoStates(P, null);
        return s;
    }

    private void RunScenarios(string label, string craft, bool moving = true, bool spinning = true, bool kal = true)
    {
        var live = Fly(craft);
        var bare = Bare(craft);
        var inv = Count(live);
        _out.WriteLine($"{label}: {live.World.Vessels[P].AssemblyParts!.Count} parts, {inv.Servos.Count} servos, {inv.Rotors.Count} rotors, {inv.Kals.Count} KALs, {live.World.Vessels[P].ServoStates?.Count ?? 0} states");

        CreateStates(live, inv);
        Print(label, "idle", Compare(live, bare, null));
        var idle = Profile(label + " idle", live, null, verbose: false);
        _out.WriteLine($"  robotics code, idle: {RoboticsMs(idle):0.0000} ms per step");
        if (moving && inv.Servos.Count > 0)
        {
            Print(label, "servos moving", Compare(live, bare, b => FlipServos(live, inv, b)));
            var p = Profile(label + " servos moving", live, b => FlipServos(live, inv, b), verbose: false);
            _out.WriteLine($"  robotics code, servos moving: {RoboticsMs(p):0.0000} ms per step");
        }
        if (spinning && inv.Rotors.Count > 0)
        {
            SpinRotors(live, inv, 0.6);
            Print(label, "rotors spinning", Compare(live, bare, null));
            var p = Profile(label + " rotors spinning", live, null, verbose: false);
            _out.WriteLine($"  robotics code, rotors spinning: {RoboticsMs(p):0.0000} ms per step");
        }
        if (kal && inv.Kals.Count > 0)
        {
            PlayKals(live, inv);
            Print(label, "KAL playing (repeat)", Compare(live, bare, null));
            var p = Profile(label + " KAL playing", live, null, verbose: false);
            // The KAL's share of the same run's step core, not its milliseconds: a loaded machine slows both alike (the absolute 0.1 ms bound
            // failed at 0.11 ms on a 10 ms step, about 1 %). A KAL that rebuilt the craft each step would cost milliseconds, several percent of it.
            var kalMs = p.GetValueOrDefault("rob.kals");
            var coreMs = p.GetValueOrDefault("sim.stepcore");
            _out.WriteLine($"  robotics code, KAL playing: {RoboticsMs(p):0.0000} ms per step, KAL alone {kalMs:0.0000} ms of a {coreMs:0.000} ms step core ({(coreMs > 0 ? 100 * kalMs / coreMs : 0):0.0} %)");
            Assert.True(coreMs > 0, "no sim.stepcore scope was recorded, so the KAL share cannot be read");
            Assert.True(kalMs < 0.05 * coreMs, $"KAL {kalMs} ms is {100 * kalMs / coreMs:0.0} % of a {coreMs} ms step core (bound 5 %)");
        }
    }

    // ── The install's own robotics crafts ────────────────────────────────────────────

    [InstallFact]
    public void The_installs_6_robotics_crafts_cost_per_step_idle_moving_spinning_and_with_the_KAL_playing()
    {
        if (Root is not { } root) { _out.WriteLine("no install"); return; }
        var crafts = Directory.EnumerateFiles(ShipsFolder(root), "*.craft").Where(f => File.ReadAllText(f).Contains("ModuleRobotic", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal).ToList();
        _out.WriteLine($"robotics crafts: {crafts.Count}");
        Assert.Equal(6, crafts.Count);
        foreach (var craft in crafts)
            RunScenarios(Path.GetFileNameWithoutExtension(craft), craft);
    }

    // ── 600 parts and 20 hinges ──────────────────────────────────────────────────────

    /// <summary>
    /// The benchmark craft with a chain of <paramref name="hinges"/> hinges and a tank at its end, mated (through the editor draft, so every node and pose is the real one) at the free upward-pointing stack node
    /// highest on the craft. The craft's own 600 parts stay as they are; a hinge's moving side is its top node, so the first hinge carries the other hinges and the tank.
    /// </summary>
    private static string BenchWithHingeChain(string root, string benchText, int hinges)
    {
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
        var draft = ((EditorAssemblyDraftCraftLoader.LoadResult.Success)EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(benchText), catalogue)).Draft;
        Assert.True(catalogue.TryGet("hinge_03", out var hingeDef) && hingeDef is not null);
        Assert.True(catalogue.TryGet("fuelTankSmall", out var tankDef) && tankDef is not null);
        AttachmentNode Node(PartDefinition d, string key) => d.GetAttachmentNodes().First(n => n.Key == key);
        string? parentId = null;
        AttachmentNode? parentNode = null;
        var bestY = double.MinValue;
        foreach (var entry in draft.Entries)
        {
            if (!catalogue.TryGet(entry.PartName, out var def) || def is null)
                continue;
            foreach (var node in def.GetAttachmentNodes().Where(n => n.Key.StartsWith("node_stack_", StringComparison.Ordinal)))
            {
                var used = entry.ChildNodeKey == node.Key || draft.Entries.Any(e => e.ParentEntryId == entry.EntryId && e.ParentNodeKey == node.Key);
                if (used)
                    continue;
                var dir = entry.AssemblyPose.Rotation.Rotate(new Vec3(node.DirX, node.DirY, node.DirZ));
                var at = entry.AssemblyPose.TransformPoint(new Vec3(node.PosX, node.PosY, node.PosZ));
                // Assembly +Y is up the craft's length axis (plan 023f): a free node pointing that way, highest, so the chain stands clear of the pad.
                if (dir.Y > -0.7 && at.Y > bestY)
                {
                    bestY = at.Y;
                    parentId = entry.EntryId;
                    parentNode = node;
                }
            }
        }
        Assert.NotNull(parentId);
        var at0 = parentId!;
        for (var k = 0; k < hinges; k++)
            at0 = draft.Attach(at0, k == 0 ? parentNode!.Value : Node(hingeDef!, "node_stack_top"), "hinge_03", Node(hingeDef!, "node_stack_bottom"), hingeDef!.MassTonnes);
        draft.Attach(at0, Node(hingeDef!, "node_stack_top"), "fuelTankSmall", Node(tankDef!, "node_stack_bottom"), tankDef!.MassTonnes);
        return EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "bench + hinges").ToConfigString();
    }

    private static string? BenchPath()
    {
        var path = Environment.GetEnvironmentVariable("PERIAPSIS_BENCH_CRAFT");
        return !string.IsNullOrEmpty(path) && File.Exists(path) ? path : null;
    }

    [InstallFact]
    public void A_600_part_craft_without_a_robotic_part_holds_no_robotic_state_and_a_step_leaves_it_alone()
    {
        if (Root is null || BenchPath() is not { } bench) { _out.WriteLine("no install or no PERIAPSIS_BENCH_CRAFT"); return; }
        var s = Fly(bench);
        _out.WriteLine($"{s.World.Vessels[P].AssemblyParts!.Count} parts");
        Assert.Null(s.World.Vessels[P].ServoStates);
        var inv = Count(s);
        Assert.Empty(inv.Servos);
        Assert.Empty(inv.Rotors);
        for (var i = 0; i < 120; i++)
            s.Step(1.0 / 60);
        Assert.Null(s.World.Vessels[P].ServoStates);
        Assert.Null(s.RotorAeroForStep);
        Assert.Equal(0.0, s.LastServoDrawRate, 1e-15);
    }

    [InstallFact]
    public void A_chain_of_20_hinges_on_the_600_part_craft_costs_per_step_idle_with_the_first_one_moving_and_with_all_moving()
    {
        if (Root is null || BenchPath() is not { } bench) { _out.WriteLine("no install or no PERIAPSIS_BENCH_CRAFT"); return; }
        var path = TempCraft(BenchWithHingeChain(Root, File.ReadAllText(bench), 20), out var dir);
        try
        {
            var live = Fly(path);
            var bare = Bare(path);
            var inv = Count(live);
            var parts = live.World.Vessels[P].AssemblyParts!;
            _out.WriteLine($"600 + 20 hinges: {parts.Count} parts, {inv.Servos.Count} servos, {live.World.Vessels[P].ServoStates?.Count ?? 0} states");
            Assert.Equal(20, inv.Servos.Count);
            // Every servo has a state at rest (what a craft whose servos the player has touched carries).
            CreateStates(live, inv);
            Assert.Equal(20, live.World.Vessels[P].ServoStates!.Count);
            // The craft hangs a tank and 19 hinges on the first one under gravity: the joints sag and settle (damped); count the steps that re-posed while they do.
            var repose = 0;
            var lastList = live.World.Vessels[P].AssemblyParts;
            var settledAt = -1;
            for (var i = 0; i < 1200; i++)
            {
                live.Step(1.0 / 60);
                if (i == 149 || i == 1199)
                {
                    var st = live.World.Vessels[P].ServoStates!;
                    _out.WriteLine($"  step {i}: " + string.Join("; ", new[] { 0, 9, 19 }.Select(k => $"hinge {k + 1} coordinate {st[inv.Servos[k]].Coordinate:0.000000} rate {st[inv.Servos[k]].Rate:0.0e+0} posed {st[inv.Servos[k]].PosedCoordinate:0.000000}")) + $" landed {live.IsLanded}");
                }
                if (!ReferenceEquals(lastList, live.World.Vessels[P].AssemblyParts))
                {
                    repose++;
                    settledAt = i;
                    lastList = live.World.Vessels[P].AssemblyParts;
                }
            }
            _out.WriteLine($"after the states were made: {repose} of 1200 steps re-posed, the last at step {settledAt}");
            Print("600 parts + 20 hinges", "idle, 20 states", Compare(live, bare, null));
            var idle = Profile("600 + 20 hinges, 20 servos at rest", live, null);
            _out.WriteLine($"  robotics code, 20 servos at rest: {RoboticsMs(idle):0.0000} ms per step (budget 0.05)");
            // The budget is 0.05 ms; a wall-clock reading on a shared machine gets a loose ceiling (it read 0.045 to 0.08 over several runs).
            Assert.True(RoboticsMs(idle) < 0.2, $"20 idle servos cost {RoboticsMs(idle)} ms per step");
            Assert.True(repose < 30, $"{repose} of 1200 steps re-posed a craft whose servos are at rest");
            // At rest a step rewrites nothing: the states dictionary and the part list are the same objects.
            var statesBefore = live.World.Vessels[P].ServoStates;
            var listBefore = live.World.Vessels[P].AssemblyParts;
            for (var i = 0; i < 30; i++)
                live.Step(1.0 / 60);
            Assert.Same(statesBefore, live.World.Vessels[P].ServoStates);
            Assert.Same(listBefore, live.World.Vessels[P].AssemblyParts);

            // Saving and resuming cost what the robotic parts add, not what the craft is: the flight save with 20 servo records against the same craft without them.
            string saveLive = live.World.ToFlightSaveText(), saveBare = bare.World.ToFlightSaveText();
            var saveLiveMs = MillisPerCall(15, () => live.World.ToFlightSaveText());
            var saveBareMs = MillisPerCall(15, () => bare.World.ToFlightSaveText());
            var loadLiveMs = MillisPerCall(15, () => Periapsis.Sim.World.World.FromFlightSave(saveLive, live.World.Bodies));
            var loadBareMs = MillisPerCall(15, () => Periapsis.Sim.World.World.FromFlightSave(saveBare, bare.World.Bodies));
            _out.WriteLine($"  flight save of {parts.Count} parts: {saveLive.Length / 1024.0:0.0} KiB with 20 servo records against {saveBare.Length / 1024.0:0.0} KiB without; write {saveLiveMs:0.00} against {saveBareMs:0.00} ms, read {loadLiveMs:0.00} against {loadBareMs:0.00} ms");
            Assert.True(saveLive.Length - saveBare.Length < 20 * 1024, "twenty servo records are a few KiB, not the craft");
            Assert.Equal(20, Periapsis.Sim.World.World.FromFlightSave(saveLive, live.World.Bodies).Vessels[P].ServoStates!.Count);

            // One hinge moving: the first, which carries the other 19 and the tank at the end (every re-pose is the whole craft's list).
            var one = new Inventory(new List<string> { inv.Servos[0] }, new List<string>(), new List<string>());
            var before = live.World.Vessels[P].AssemblyParts!.Select(p => p.LocalPose.Position).ToList();
            FlipServos(live, one, 0);
            for (var i = 0; i < 60; i++)
                live.Step(1.0 / 60);
            var after = live.World.Vessels[P].AssemblyParts!.Select(p => p.LocalPose.Position).ToList();
            var moved = before.Zip(after).Count(t => (t.First - t.Second).Magnitude > 1e-6);
            var infoOne = live.GetServoInfo(P, inv.Servos[0])!.Value;
            _out.WriteLine($"hinge 1 after 1 s: coordinate {infoOne.Coordinate:0.00}, target {infoOne.Target:0.00}, loop locked {infoOne.LoopLocked}; parts that changed place: {moved} of {parts.Count}");
            Assert.True(moved >= 20, "the first hinge carries the 19 others and the tank");

            var moving = Profile("600 + 20 hinges, one moving", live, b => FlipServos(live, one, b));
            _out.WriteLine($"  robotics code, one hinge moving: {RoboticsMs(moving):0.0000} ms per step (budget 0.5: joint step, pose, composite mass, commit)");
            Print("600 parts + 20 hinges", "1 hinge moving", Compare(live, bare, b => FlipServos(live, one, b)));
            Profile("600 + 20 hinges, one moving", live, b => FlipServos(live, one, b), allocations: true);
            var all = Profile("600 + 20 hinges, all moving", live, b => FlipServos(live, inv, b));
            _out.WriteLine($"  robotics code, 20 hinges moving: {RoboticsMs(all):0.0000} ms per step");
            Print("600 parts + 20 hinges", "20 hinges moving", Compare(live, bare, b => FlipServos(live, inv, b)));
            Assert.True(RoboticsMs(moving) < 1.5, $"one moving hinge costs {RoboticsMs(moving)} ms per step in the robotics code");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [InstallFact]
    public void A_moving_hinge_on_the_600_part_craft_flies_the_same_twice_to_the_bit_through_the_fixed_aero_chunks()
    {
        if (Root is null || BenchPath() is not { } bench) { _out.WriteLine("no install or no PERIAPSIS_BENCH_CRAFT"); return; }
        var path = TempCraft(BenchWithHingeChain(Root, File.ReadAllText(bench), 6), out var dir);
        try
        {
            // The aero sample runs in fixed chunks of 48 parts by index on the thread pool (plan 391); the posed parts must see the same chunks, so two runs agree whatever the pool does. Two sessions step in turns.
            var a = Fly(path);
            var b = Fly(path);
            var inv = Count(a);
            Assert.Equal(6, inv.Servos.Count);
            var one = new Inventory(new List<string> { inv.Servos[0] }, new List<string>(), new List<string>());
            FlipServos(a, one, 0);
            FlipServos(b, one, 0);
            for (var i = 0; i < 240; i++)
            {
                a.Step(1.0 / 60);
                b.Step(1.0 / 60);
            }
            Assert.True(a.TryPrimaryPhys(out var pa, out _));
            Assert.True(b.TryPrimaryPhys(out var pb, out _));
            Assert.Equal(pa.Position, pb.Position);
            Assert.Equal(pa.Velocity, pb.Velocity);
            a.TryGetServoState(P, inv.Servos[0], out var sa, out _);
            b.TryGetServoState(P, inv.Servos[0], out var sb, out _);
            Assert.Equal(sa, sb);
            Assert.Equal(a.World.Vessels[P].AssemblyParts!.Select(p => p.LocalPose), b.World.Vessels[P].AssemblyParts!.Select(p => p.LocalPose));
            Assert.True(sa.Coordinate > 90.0 + 1.0, $"the hinge moved: {sa.Coordinate}");
            _out.WriteLine($"two runs of {a.World.Vessels[P].AssemblyParts!.Count} parts, hinge at {sa.Coordinate:0.00}: position and velocity equal to the bit");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Plan 474: a pose change is local ─────────────────────────────────────────────

    [InstallFact]
    public void A_moving_hinge_on_the_600_part_craft_leaves_every_pose_cache_equal_to_a_full_rebuild()
    {
        if (Root is null || BenchPath() is not { } bench) { _out.WriteLine("no install or no PERIAPSIS_BENCH_CRAFT"); return; }
        var path = TempCraft(BenchWithHingeChain(Root, File.ReadAllText(bench), 6), out var dir);
        try
        {
            var s = Fly(path);
            var inv = Count(s);
            var one = new Inventory(new List<string> { inv.Servos[0] }, new List<string>(), new List<string>());
            Assert.Empty(s.VerifyPoseCaches());
            var swings = 0;
            var lastList = s.World.Vessels[P].AssemblyParts;
            for (var round = 0; round < 3; round++)
            {
                FlipServos(s, one, round);
                for (var i = 0; i < 150; i++)
                {
                    s.Step(1.0 / 60);
                    if (!ReferenceEquals(lastList, s.World.Vessels[P].AssemblyParts))
                    {
                        lastList = s.World.Vessels[P].AssemblyParts;
                        swings++;
                    }
                    if (i % 5 == 0)
                    {
                        Assert.Empty(s.VerifyPoseCaches(out var compared));
                        Assert.True(compared >= 3, $"only {compared} caches were built for the current part list (the centre of mass and inertia are always one)");
                    }
                }
            }
            Assert.True(swings > 50, $"the hinge re-posed the craft on {swings} steps");
            _out.WriteLine($"{swings} re-posed steps, every fifth step the held drag occlusion, hull points and panel axes equal a rebuild from scratch");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [InstallFact]
    public void The_installs_robotics_crafts_moving_their_servos_leave_every_pose_cache_equal_to_a_full_rebuild()
    {
        if (Root is not { } root) { _out.WriteLine("no install"); return; }
        var crafts = Directory.EnumerateFiles(ShipsFolder(root), "*.craft").Where(f => File.ReadAllText(f).Contains("ModuleRobotic", StringComparison.Ordinal)).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(6, crafts.Count);
        foreach (var craft in crafts)
        {
            var s = Fly(craft);
            var inv = Count(s);
            if (inv.Servos.Count == 0)
                continue;
            Assert.Empty(s.VerifyPoseCaches());
            var reposed = 0;
            var lastList = s.World.Vessels[P].AssemblyParts;
            for (var round = 0; round < 2; round++)
            {
                FlipServos(s, inv, round);
                for (var i = 0; i < 120; i++)
                {
                    s.Step(1.0 / 60);
                    if (!ReferenceEquals(lastList, s.World.Vessels[P].AssemblyParts))
                    {
                        lastList = s.World.Vessels[P].AssemblyParts;
                        reposed++;
                    }
                    if (i % 6 == 0)
                    {
                        var problems = s.VerifyPoseCaches(out var compared);
                        Assert.True(problems.Count == 0, Path.GetFileNameWithoutExtension(craft) + ": " + string.Join("; ", problems.Take(5)));
                        Assert.True(compared >= 2, Path.GetFileNameWithoutExtension(craft) + $": only {compared} caches were built for the current part list");
                    }
                }
            }
            _out.WriteLine($"{Path.GetFileNameWithoutExtension(craft)}: {inv.Servos.Count} servos, {reposed} re-posed steps, caches equal a rebuild");
        }
    }

    // ── 8 rotors with 24 blades ──────────────────────────────────────────────────────

    private static string RotorsCraft(int rotors, int bladesEach)
    {
        var sb = new StringBuilder("ship = rotors\nversion = 1.12.5\ntype = SPH\n");
        void Part(string id, double x, double y, double z, IEnumerable<string> links, string? parent)
        {
            sb.Append("PART\n{\n\tpart = ").Append(id).Append("\n\tpos = ").Append(x.ToString("0.###", Ci)).Append(',').Append(y.ToString("0.###", Ci)).Append(',').Append(z.ToString("0.###", Ci))
                .Append("\n\trot = 0,0,0,1\n\tistg = -1\n\tdstg = 0\n\tsqor = -1\n");
            foreach (var l in links)
                sb.Append("\tlink = ").Append(l).Append('\n');
            if (parent is not null)
                sb.Append("\tattN = bottom,").Append(parent).Append('\n');
            sb.Append("}\n");
        }
        var rotorIds = Enumerable.Range(0, rotors).Select(r => "rotor.02s_" + (100 + r)).ToList();
        Part("Mark1-2Pod_1", 0, 3, 0, rotorIds, null);
        for (var r = 0; r < rotors; r++)
        {
            var angle = 2 * System.Math.PI * r / rotors;
            double cx = 8 * System.Math.Cos(angle), cz = 8 * System.Math.Sin(angle);
            var blades = Enumerable.Range(0, bladesEach).Select(b => "mediumHeliBlade_" + (1000 + r * 100 + b)).ToList();
            Part(rotorIds[r], cx, 3.5, cz, blades, "Mark1-2Pod_1");
            for (var b = 0; b < bladesEach; b++)
            {
                var a = 2 * System.Math.PI * b / bladesEach;
                Part(blades[b], cx + 1.5 * System.Math.Cos(a), 3.9, cz + 1.5 * System.Math.Sin(a), Array.Empty<string>(), rotorIds[r]);
            }
        }
        return sb.ToString();
    }

    [InstallFact]
    public void Eight_rotors_with_24_blades_each_cost_per_step_spinning()
    {
        Assert.NotNull(Root);
        var path = TempCraft(RotorsCraft(8, 24), out var dir);
        try
        {
            var live = Fly(path);
            var bare = Bare(path);
            var inv = Count(live);
            _out.WriteLine($"8 rotors: {live.World.Vessels[P].AssemblyParts!.Count} parts, {inv.Rotors.Count} rotors");
            Assert.Equal(8, inv.Rotors.Count);
            CreateStates(live, inv);
            Print("8 rotors x 24 blades", "at rest", Compare(live, bare, null));
            var rest = Profile("8 rotors x 24 blades, at rest", live, null);
            SpinRotors(live, inv, 0.6);
            Print("8 rotors x 24 blades", "spinning", Compare(live, bare, null));
            var spin = Profile("8 rotors x 24 blades, spinning", live, null);
            Profile("8 rotors x 24 blades, spinning", live, null, allocations: true);
            // The blade aero of the 192 blades: what the vessel's aero sample and the rotors' own torque sample cost over the same craft at rest.
            var bladeAero = spin.GetValueOrDefault("aero.sample") - rest.GetValueOrDefault("aero.sample") + spin.GetValueOrDefault("rob.rotors") - rest.GetValueOrDefault("rob.rotors");
            _out.WriteLine($"  blade aero of 192 blades, spinning over at rest: {bladeAero:0.000} ms per step (budget 1.0 at K = 8 samples); rotors' own step {spin.GetValueOrDefault("rob.rotors"):0.000} ms, at rest {rest.GetValueOrDefault("rob.rotors"):0.000} ms");
            _out.WriteLine($"altitude {live.PrimaryPhysics!.Value.Position.Magnitude - 600_000.0:0} (landed {live.IsLanded})");
            Assert.NotNull(live.RotorAeroForStep);
            var blades = live.RotorAeroForStep!.Rotors.Sum(r => r.BladeIds.Count);
            _out.WriteLine($"blades in the rotor aero set: {blades} (denominator 192)");
            Assert.Equal(192, blades);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
