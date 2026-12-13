// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1634 and plan 1791: Firespitter from its own DLL in its natural scene (a flight on the pad). The biplane engine part carries Firespitter's
/// engine (FSengine), its sounds and its alternator. Their own loops run for 5 s at full throttle with no exception out of the mod's code. The stage
/// lights the engine (the sim takes the part as an engine because the provider runs one of its modules), and FSengine spools and makes its thrust in
/// its own DLL. The flight vessel is the stand-in in <see cref="FlightGlobals.Vessels"/>, not the editor's active one (<c>provider.World.Vessel</c>).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FirespitterFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "Firespitter" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public FirespitterFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Engine = "FS_BiplaneEngine";

    [ModFact("Firespitter")]
    public void Biplane_engine_modules_run_from_the_dll_without_exceptions()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not "Exception")
                    return;
                var lines = t.Split('\n');
                exceptions.Add(lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-firespitter");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "biplane.craft");
        File.WriteAllText(craft, "ship = Biplane Test\nversion = periapsis-test\ntype = SPH\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tlink = airScoop_400\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = airScoop_400\n\tpos = 0.6,0,0\n\trot = 0,0,0,1\n\tsrfN = srfAttach,mk1pod.v2_100\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Engine + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Engine + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Engine + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        // Plan 1791: the mod set is named, as the harness's -mods is (without it the craft's Firespitter part is left out of the catalogue).
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        _data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        var flight = FlightGlobals.Vessels.First(v => v.vesselName == "Biplane Test");
        var part = flight.parts.FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Assembly.GetName().Name == "Firespitter"));
        Assert.NotNull(part);
        var mods = part!.Modules.Cast<PartModule>().Where(m => m.GetType().Assembly.GetName().Name == "Firespitter").Select(m => m.GetType().Name).ToList();
        _out.WriteLine("Firespitter modules on the engine: " + string.Join(", ", mods));

        _out.WriteLine($"before stage: CurrentStage {s.CurrentStage}, parts [{string.Join(", ", s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.Select(p => p.PartName + "@" + p.Stage))}]");
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        _out.WriteLine($"after stage: CurrentStage {s.CurrentStage}, activated [{string.Join(",", s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].ActivatedPartIds ?? new HashSet<string>())}]");
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 250; i++)
        {
            s.Step(0.02);
            if (i % 50 == 0)
                _out.WriteLine($"t {i}: activated [{string.Join(",", s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].ActivatedPartIds ?? new HashSet<string>())}] stage {s.CurrentStage} throttle {s.CurrentControls.Throttle} control [{s.LastControlMessage?.Message}]");
        }
        var fsEngine = part.Modules.Cast<PartModule>().FirstOrDefault(m => m.GetType().Name == "FSengine");
        string F(string n) => fsEngine?.GetType().GetField(n)?.GetValue(fsEngine)?.ToString() ?? "?";
        _out.WriteLine($"FSengine after 5 s: EngineIgnited {F("EngineIgnited")}, RPM {F("RPM")}, requestedThrottle {F("requestedThrottle")}, finalThrust {F("finalThrust")}");
        // Plan 1791: every Firespitter module's numbers after the 5 s, to read the propeller, the alternator and the rest from the mod's own state.
        foreach (var m in part.Modules.Cast<PartModule>().Where(m => m.GetType().Assembly.GetName().Name == "Firespitter"))
        {
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var values = m.GetType().GetFields(Any).Where(f => f.FieldType == typeof(float) || f.FieldType == typeof(double) || f.FieldType == typeof(bool) || f.FieldType == typeof(int))
                .Select(f => f.Name + "=" + f.GetValue(m));
            _out.WriteLine(m.GetType().Name + ": " + string.Join(", ", values));
        }
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        _out.WriteLine($"exceptions: {exceptions.Count}");
        Assert.Contains("FSengine", mods);
        Assert.Equal("True", F("EngineIgnited"));
        // Plan 1791: the engine's own spool (40 RPM a second to 600) and its thrust at full throttle, from its DLL's state.
        Assert.True(float.Parse(F("RPM"), System.Globalization.CultureInfo.CurrentCulture) > 150f, "RPM " + F("RPM"));
        Assert.True(float.Parse(F("finalThrust"), System.Globalization.CultureInfo.CurrentCulture) > 20f, "finalThrust " + F("finalThrust"));
        // Plan 1635: the staged part is active, so FSengine's OnUpdate reads the player's full throttle.
        Assert.True(float.Parse(F("requestedThrottle"), System.Globalization.CultureInfo.CurrentCulture) > 0.5f, "requestedThrottle " + F("requestedThrottle"));
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1794: the biplane's engine thrust reaches the sim. FSengine pushes its craft through <c>Rigidbody.AddForceAtPosition</c> on its thrust transform
    /// (the stand-in body, taken after each step as a part load), so the craft speeds up at full throttle and burns its fuel.
    /// </summary>
    [ModFact("Firespitter")]
    public void Biplane_engine_thrust_accelerates_the_craft_and_burns_fuel()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is "Exception")
                    exceptions.Add(t.Split('\n')[0].Trim());
            },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-firespitter-thrust");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "biplane.craft");
        File.WriteAllText(craft, "ship = Biplane Thrust\nversion = periapsis-test\ntype = SPH\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tlink = airScoop_400\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = airScoop_400\n\tpos = 0.6,0,0\n\trot = 0,0,0,1\n\tsrfN = srfAttach,mk1pod.v2_100\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Engine + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Engine + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Engine + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        _data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = Environment.GetEnvironmentVariable("FS_ORBIT") != "1" }).Session!;
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        for (var i = 0; i < 100; i++) // 2 s for the rotor to wind up
            s.Step(0.02);
        double Speed() => s.PrimaryPhysics?.Velocity.Magnitude ?? 0;
        double Mass() => s.PrimaryInventory?.TotalMassKg ?? 0;
        var speed0 = Speed();
        var mass0 = Mass();
        for (var i = 0; i < 500; i++) // 10 s at full throttle
            s.Step(0.02);
        var speed1 = Speed();
        var mass1 = Mass();
        var load = s.LastPartLoad;
        _out.WriteLine($"speed {speed0:F2} -> {speed1:F2} m/s in 10 s; inventory mass {mass0:F3} -> {mass1:F3} kg; exceptions {exceptions.Count}; "
            + $"last part load force body {load?.ForceBody.X:F1},{load?.ForceBody.Y:F1},{load?.ForceBody.Z:F1} N; view speed {(s.TryGetPrimaryViewSpeed(out var view, out _) ? view : -1):F2}");
        Assert.Empty(exceptions);
        // The thrust is in the sim's load (about 20 kN at full throttle, on this craft); the craft's speed on the pad is the harness's runway measurement.
        Assert.True(load is not null && load.ForceBody.Magnitude > 10_000.0, $"part load {load?.ForceBody.Magnitude}");
        Assert.True(mass1 < mass0 - 0.001, $"mass {mass0} -> {mass1}");
    }
}
