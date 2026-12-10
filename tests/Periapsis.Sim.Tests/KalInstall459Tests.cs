// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 459, robotics step 7 against the install (every test returns early without an install): the one controller part, the 8 KAL modules the install's own crafts save (5 of the 220 crafts: 24 axes on rotors and blades, 8 of 8
/// stopped at 0, once, forward, full speed, length 5 seconds), their saved form read and written back, and each of the 5 crafts launched and played through, its last key values standing in the servos', rotors' and blades' settings.
/// Numbers are printed with their denominators; what the controller does with them is <c>[H]</c> (roadmap observation 1 for the program's saved form is now answered for the axes, not for the controlled actions, which the install never fills).
/// </summary>
[Trait("Tier", "Install")]
public class KalInstall459Tests
{
    private readonly ITestOutputHelper _output;

    public KalInstall459Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    [InstallFact]
    public void The_install_holds_one_controller_part_and_it_offers_the_twelve_actions()
    {
        if (Root is not { } root)
            return;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
        var controllers = catalogue.Parts.Where(p => p.Robotics?.Controller is not null).ToList();
        _output.WriteLine($"controller parts: {controllers.Count}: {string.Join(", ", controllers.Select(p => p.JoinKey))}");
        Assert.Single(controllers);
        var spec = controllers[0].Robotics!.Controller!;
        _output.WriteLine($"{controllers[0].JoinKey}: {spec.ElectricChargeRate} EC/s, mapActionsToSymmetryParts = {spec.MapActionsToSymmetryParts}");
        Assert.Equal(KalConstants.DefaultEcPerSecond, spec.ElectricChargeRate, 1e-12);
        Assert.False(spec.MapActionsToSymmetryParts);
        Assert.Equal(12, ActionCatalogue.For(controllers[0]).Count(a => a.Key.Module == "ModuleRoboticController"));
        // Every servo and rotor part of the install offers a track at least its target; a blade offers its deploy angle.
        var servos = catalogue.Parts.Where(p => p.Robotics?.Servo is not null).ToList();
        Assert.Equal(21, servos.Count);
        Assert.All(servos, p => Assert.Contains(KalField.Target, new KalTargetPart("x", "x", p.Robotics!.Servo!).Fields));
        Assert.Equal(new[] { KalField.DeployAngle }, new KalTargetPart("x", "x", null, 15.0).Fields);
    }

    private sealed record Found(string Craft, CraftPart Part, ConfigNode Module);

    private static List<Found> KalModules(string root)
    {
        var found = new List<Found>();
        // The install's own crafts only: `saves/` changes whenever the owner plays the original (owner, 2026-10-29).
        var saves = Path.Combine(root, "saves") + Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(root, "*.craft", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            if (file.StartsWith(saves, StringComparison.OrdinalIgnoreCase))
                continue;
            var craft = CraftDocument.Parse(File.ReadAllText(file));
            foreach (var part in craft.Parts)
            {
                foreach (var node in part.ChildNodes)
                {
                    if (node.Name == "MODULE" && node.GetValues("name") is { Count: > 0 } n && n[0].Trim() == "ModuleRoboticController")
                        found.Add(new Found(file, part, node));
                }
            }
        }
        return found;
    }

    private static Func<string, string?> Resolver(CraftDocument craft)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in craft.Parts)
        {
            if (p.GetFirst("persistentId") is { } id)
                map[id.Trim()] = p.PartValue;
        }
        return id => map.TryGetValue(id, out var value) ? value : null;
    }

    [InstallFact]
    public void The_installs_8_kal_modules_read_with_every_part_found_and_write_back_to_the_same_program()
    {
        if (Root is not { } root)
            return;
        var modules = KalModules(root);
        var crafts = modules.Select(m => m.Craft).Distinct().ToList();
        _output.WriteLine($"KAL modules: {modules.Count} in {crafts.Count} crafts");
        Assert.Equal(8, modules.Count);
        Assert.Equal(5, crafts.Count);
        var axes = 0;
        var tracks = 0;
        var fields = new Dictionary<string, int>(StringComparer.Ordinal);
        var tangentModes = new Dictionary<KalTangents, int>();
        foreach (var m in modules)
        {
            var craft = CraftDocument.Parse(File.ReadAllText(m.Craft));
            var (program, state) = KalCodec.ReadModule(m.Module, Resolver(craft), out var dropped);
            var axisNodes = m.Module.Nodes.First(n => n.Name == KalCodec.AxesNode).Nodes.Where(n => n.Name == KalCodec.AxisNode).ToList();
            axes += axisNodes.Count;
            tracks += program.Tracks.Count;
            foreach (var a in axisNodes)
            {
                var name = a.GetValues("axisName")[0].Trim();
                fields[name] = fields.GetValueOrDefault(name) + 1;
            }
            foreach (var t in program.Tracks)
            {
                foreach (var k in t.Keys)
                    tangentModes[k.Mode] = tangentModes.GetValueOrDefault(k.Mode) + 1;
            }
            _output.WriteLine($"{Path.GetFileName(m.Craft)} {m.Part.PartValue}: {axisNodes.Count} axes -> {program.Tracks.Count} tracks, dropped {dropped}, length {program.Length}, speed {program.Speed * 100}%, mode {program.Mode}, play head {state.PlayHead}, {state.Run}, direction {state.Direction}");
            Assert.Equal(0, dropped);
            Assert.NotEmpty(program.Tracks);
            Assert.Equal(KalConstants.DefaultLength, program.Length);
            Assert.Equal(1.0, program.Speed);
            Assert.Equal(KalMode.Once, program.Mode);
            Assert.Equal(0.0, state.PlayHead);
            Assert.Equal(KalRun.Stopped, state.Run);
            Assert.Equal(1, state.Direction);
            // Written back and read again: the same program, to the bit.
            var again = KalCodec.ReadModule(KalCodec.WriteModule(program, id => id, t => KalAxisNames.For(t.Field, null))!, id => id, out _).Program;
            Assert.Equal(program, again);
        }
        _output.WriteLine($"axes: {axes} (denominator 24), tracks {tracks}; by axis name: {string.Join(", ", fields.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + " " + f.Value))}");
        _output.WriteLine($"key tangent modes: {string.Join(", ", tangentModes.OrderBy(t => t.Key).Select(t => t.Key + " " + t.Value))}");
        Assert.Equal(24, axes);
        Assert.Equal(16, fields["deployAngle"]);
        Assert.Equal(6, fields["rpmLimit"]);
        Assert.Equal(2, fields["servoMotorLimit"]);
        Assert.Equal(24, fields.Values.Sum());
    }

    private static DemoFreePlaySession Fly(string craftPath)
    {
        var request = new FlightSessionRequest { InstallRoot = Root!, Data = Periapsis.Sim.Tests.SharedElevation.Data(Root!), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craftPath, SpawnOnPad = true, AltitudeMetres = 5_000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        for (var i = 0; i < 10; i++)
            s.Step(1.0 / 60);
        return s;
    }

    [InstallFact]
    public void Each_of_the_5_stock_crafts_with_a_kal_plays_its_program_and_the_last_key_values_stand_in_the_rotors_and_blades()
    {
        if (Root is not { } root)
            return;
        var modules = KalModules(root);
        var played = 0;
        var checkedValues = 0;
        foreach (var file in modules.Select(m => m.Craft).Distinct())
        {
            var s = Fly(file);
            var parts = s.World.Vessels[0].AssemblyParts!;
            var kals = parts.Where(p => s.IsKalPart(p.PartName)).ToList();
            var expectedKals = modules.Count(m => m.Craft == file);
            _output.WriteLine($"{Path.GetFileName(file)}: {kals.Count} KAL part(s) (denominator {expectedKals}), {parts.Count} parts");
            Assert.Equal(expectedKals, kals.Count);
            var targets = s.GetKalTargets(0).ToDictionary(t => t.PartId, StringComparer.Ordinal);
            // What the program leaves in each field: the last key of the last KAL (in part order) that drives it.
            var expected = new Dictionary<(string Part, KalField Field), double>();
            foreach (var kal in kals)
            {
                var info = s.GetKalInfo(0, kal.PartInstanceId)!.Value;
                Assert.Equal(0, info.Missing);
                Assert.True(info.Tracks > 0);
                Assert.Equal(KalRun.Stopped, info.Run);
                foreach (var track in s.GetKalState(0, kal.PartInstanceId)!.Program.Tracks)
                {
                    Assert.True(targets.ContainsKey(track.PartId), track.PartId + " is a part a track can drive");
                    expected[(track.PartId, track.Field)] = track.Keys[^1].Value;
                }
            }
            foreach (var kal in kals)
                Assert.Null(s.ExecuteAction(0, kal.PartInstanceId, DemoFreePlaySession.ActionKalPlayForward));
            for (var i = 0; i < (int)(5.5 * 60); i++)
                s.Step(1.0 / 60);
            foreach (var kal in kals)
            {
                var info = s.GetKalInfo(0, kal.PartInstanceId)!.Value;
                Assert.Equal(KalRun.Stopped, info.Run);
                Assert.Equal(5.0, info.PlayHead, 1e-9);
            }
            // Every written value is where a rotor's settings or a blade's rotor's pitch say it is.
            var rotorPitchBy = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var ((part, field), value) in expected)
            {
                if (field == KalField.DeployAngle)
                {
                    Assert.True(targets[part].IsBlade);
                    var range = targets[part].BladeRangeDegrees;
                    // The rotor that carries the blade is the one whose pitch moved: find it by its settings.
                    var wanted = System.Math.Clamp(value / range, -1.0, 1.0);
                    var rotors = s.World.Vessels[0].ServoStates!.Where(kv => kv.Value.Settings.Pitch is { } p && System.Math.Abs(p - wanted) < 1e-9).ToList();
                    Assert.NotEmpty(rotors);
                }
                else
                {
                    Assert.True(s.TryGetServoState(0, part, out var state, out var servo), part + " has servo settings");
                    var settings = state.Settings;
                    var got = field == KalField.Target ? settings.Target!.Value : field == KalField.TorqueLimit ? settings.TorqueLimit!.Value * 100.0 : double.NaN;
                    var want = field == KalField.Target ? System.Math.Clamp(value, 0.0, servo.Spec.RpmLimit ?? servo.Spec.TraverseMax) : System.Math.Clamp(value, 0.0, 100.0);
                    Assert.Equal(want, got, 1e-6);
                }
                checkedValues++;
            }
            played++;
        }
        _output.WriteLine($"crafts played: {played} of 5; last key values checked: {checkedValues}");
        Assert.Equal(5, played);
    }
}
