// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Reflection;
using Periapsis.Data.Content;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1810: Firespitter's propeller spinner, alternator and steering gear from their own DLLs. Each test reads the mod's own fields and the
/// part's transform after a run; none is re-implemented.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FirespitterPartsFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "Firespitter" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public FirespitterPartsFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Engine = "FS_BiplaneEngine";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>
    /// Plan 1810: the propeller spinner's engine is the part's FSengine (its engineID is "", not null: the serializer's rule), so its current RPM
    /// follows the engine's RPM (200 of 600 five seconds after the stage). The alternator takes charge into the vessel's battery (50 units, drained to 5).
    /// </summary>
    [ModFact("Firespitter")]
    public void Propeller_spins_and_alternator_charges_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(t.Split('\n')[0].Trim()); },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-firespitter-parts");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "biplane.craft");
        File.WriteAllText(craft, "ship = Biplane Parts\nversion = periapsis-test\ntype = SPH\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tRESOURCE\n\t{\n\t\tname = ElectricCharge\n\t\tamount = 5\n\t\tmaxAmount = 50\n\t}\n\tlink = fuelTank_200\n\tlink = airScoop_400\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = airScoop_400\n\tpos = 0.6,0,0\n\trot = 0,0,0,1\n\tsrfN = srfAttach,mk1pod.v2_100\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = " + Engine + "_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom," + Engine + "_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Engine + "_300\n\tpos = 0,-3.0,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        _data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        var flight = FlightGlobals.Vessels.First(v => v.vesselName == "Biplane Parts");
        var part = flight.parts.First(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "FSalternator"));
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        double Ec() => s.PrimaryInventory?.Tanks.Where(t => t.Definition.Name == "ElectricCharge").Sum(t => t.Amount) ?? 0.0;
        var prop = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "FSplanePropellerSpinner");
        var engine = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "FSengine");
        var ec0 = Ec();
        for (var i = 0; i < 300; i++)
            s.Step(0.02);
        var wrapperType = Get(Get(prop, "engine"), "type")?.ToString();
        var currentRpm = Convert.ToDouble(Get(prop, "currentRPM"));
        var engineRpm = Convert.ToDouble(Get(engine, "RPM"));
        _out.WriteLine($"FSengine RPM {engineRpm:F1} of {Get(engine, "maxRPM")}; propeller wrapper {wrapperType}, currentRPM {currentRpm:F3} (RPM/maxRPM {engineRpm / 600.0:F3}); EC {ec0:F3} -> {Ec():F3}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Equal("FSengine", wrapperType);
        Assert.True(engineRpm > 150, $"engine RPM {engineRpm}");
        Assert.True(Math.Abs(currentRpm - engineRpm / 600.0) < 0.02, $"currentRPM {currentRpm} vs engine {engineRpm / 600.0}");
        Assert.True(Ec() - ec0 > 0.2, $"EC {ec0} -> {Ec()}");
        Assert.Empty(exceptions);
    }

    /// <summary>
    /// Plan 1810: a fighter tail gear's FSpartTurner steers from the vessel's wheel steer (the stock wheels' command, now passed to the mod's controls).
    /// With steering enabled, full input turns the gear's transform to -25 degrees and the reverse input to +25 degrees (the mod's steer multiplier 25).
    /// </summary>
    [ModFact("Firespitter")]
    public void Tail_gear_steers_from_the_wheel_steer_input()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "Firespitter" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => { if (k is "Exception") exceptions.Add(t.Split('\n')[0].Trim()); },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-modhost-firespitter-steer");
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "steer.craft");
        File.WriteAllText(craft, "ship = Steer Test\nversion = periapsis-test\ntype = SPH\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = fuelTank_200\n\tattN = bottom,fuelTank_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = fuelTank_200\n\tpos = 0,-1.4,0\n\trot = 0,0,0,1\n\tlink = FSfighterTailGear_300\n\tattN = top,mk1pod.v2_100_0|0|0\n\tattN = bottom,FSfighterTailGear_300_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = FSfighterTailGear_300\n\tpos = 0,-2.6,0\n\trot = 0,0,0,1\n\tistg = 0\n\tattN = top,fuelTank_200_0|0|0\n}\n\n");
        using var _mods = ModSelectionScope.Set(ModSet.ParseArgument("Firespitter"));
        _data = InstallData.Read(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        var flight = FlightGlobals.Vessels.First(v => v.vesselName == "Steer Test");
        var part = flight.parts.First(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "FSpartTurner"));
        var turner = part.Modules.Cast<PartModule>().First(m => m.GetType().Name == "FSpartTurner");
        // The gear's part is active once staged, so its turner's OnUpdate reads the steer input.
        s.SetControls(s.CurrentControls with { Throttle = 0.0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { StageRequested = false });
        turner.GetType().GetField("steeringEnabled", Any)!.SetValue(turner, true);
        var partTransforms = (System.Collections.IEnumerable)Get(turner, "partTransforms")!;
        UnityEngine.Transform? first = null;
        foreach (var t in partTransforms)
        {
            first = t as UnityEngine.Transform;
            break;
        }
        double ZAngle()
        {
            if (first is null)
                return double.NaN;
            var y = first.localEulerAngles.y; // the steering axis (rotationDirectionY = 1 in the gear's config)
            return y > 180 ? y - 360 : y;
        }
        var angles = new Dictionary<string, double>();
        for (var i = 0; i < 150; i++)
        {
            s.SetControls(s.CurrentControls with { WheelSteer = i < 75 ? 1.0 : -1.0 });
            s.Step(0.02);
            if (i == 60)
                angles["full left"] = ZAngle();
            if (i == 140)
                angles["full right"] = ZAngle();
        }
        _out.WriteLine($"gear transform z: input +1 -> {angles["full left"]:F1} deg, input -1 -> {angles["full right"]:F1} deg; wheelSteer {flight.ctrlState.wheelSteer:F2}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.True(Math.Abs(angles["full left"] + 25) < 1.0, $"input +1: {angles["full left"]}");
        Assert.True(Math.Abs(angles["full right"] - 25) < 1.0, $"input -1: {angles["full right"]}");
        Assert.Empty(exceptions);
    }

    private static object? Get(object? o, string field) =>
        o is null ? null : o.GetType().GetField(field, Any)?.GetValue(o) ?? o.GetType().GetProperty(field, Any)?.GetValue(o);
}
