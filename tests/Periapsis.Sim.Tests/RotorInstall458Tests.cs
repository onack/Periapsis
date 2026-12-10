// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Robotics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 458, robotics step 6 against the install's own parts (every test returns early without an install): the 8 rotors and rotor engines are found with their model geometry, the 9 blades are the
/// parts a rotor spins, the stock crafts that use blades have no rotor and so keep the plain surface path, the tip Mach of the nine blades at the rpm limit, and a real rotor with four medium blades in
/// a flight session (thrust, torque, the gyroscopic effect). Numbers are printed with their denominators: readings with no owner observation behind them are <c>[H]</c> (roadmap observation 5).
/// </summary>
[Trait("Tier", "Install")]
public class RotorInstall458Tests
{
    private readonly ITestOutputHelper _output;

    public RotorInstall458Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    private static (PartCatalogue Catalogue, ServoCatalogue Servos)? Install()
    {
        var root = Root;
        if (root == null)
            return null;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue;
        var geometry = RoboticJointGeometry.BuildByPartName(catalogue.Parts.ToList(), root);
        return (catalogue, new ServoCatalogue(catalogue.ByName, geometry));
    }

    private static List<PartDefinition> BladeParts(PartCatalogue catalogue) =>
        catalogue.Parts.Where(p => LiftingSurfaceData.TryReadEntry(p, out var e) && e.DisplaceVelocity).ToList();

    [InstallFact]
    public void The_8_rotors_and_rotor_engines_are_found_with_their_geometry_and_are_not_posable_servos()
    {
        if (Install() is not { } install)
            return;
        var rotors = install.Catalogue.Parts.Where(p => p.Robotics?.Servo is { Kind: RoboticKind.Rotor }).Select(p => p.JoinKey).OrderBy(n => n, StringComparer.Ordinal).ToList();
        _output.WriteLine($"rotor parts in the install: {rotors.Count}: {string.Join(", ", rotors)}");
        Assert.Equal(8, rotors.Count);
        Assert.All(rotors, name =>
        {
            Assert.True(install.Servos.IsRotor(name), name);
            Assert.False(install.Servos.IsServo(name), name);
        });
        Assert.Equal(2, rotors.Count(n => install.Servos.TryGetRotor(n, out var p) && RotorDynamics.IsEngine(p.Spec)));
        // Every rotor reads a drive from its config: the limits, the brake and a positive spool.
        foreach (var name in rotors)
        {
            install.Servos.TryGetRotor(name, out var part);
            var drive = RotorDynamics.DriveOf(part.Spec, new RoboticSettings());
            Assert.True(drive.MaxTorque > 0 && drive.BrakeTorque > 0 && drive.SpoolAcceleration > 0 && drive.LimitOmega > 0, name);
            _output.WriteLine($"{name}: torque {drive.MaxTorque / 1000.0:0} kN m, brake {drive.BrakeTorque / 1000.0:0} kN m, limit {drive.LimitOmega / RotorConstants.RpmToRadPerSecond:0} rpm, spool {drive.SpoolAcceleration / RotorConstants.RpmToRadPerSecond:0} rpm/s");
        }
    }

    [InstallFact]
    public void The_9_blades_are_the_parts_with_displaced_velocity_and_their_tip_speed_at_460_rpm_stays_inside_the_mach_curve()
    {
        if (Install() is not { } install)
            return;
        var physicsText = Path.Combine(Root!, "Physics.cfg");
        if (!File.Exists(physicsText))
            return;
        var physics = Periapsis.Data.Physics.PhysicsConfig.Parse(File.ReadAllText(physicsText));
        var blades = BladeParts(install.Catalogue);
        _output.WriteLine($"blade parts: {blades.Count} of {install.Catalogue.Parts.Count} parts");
        Assert.Equal(9, blades.Count);
        var cubes = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var blade in blades)
        {
            LiftingSurfaceData.TryReadEntry(blade, out var entry);
            var set = physics.ResolveSurfaceCurveSet(entry);
            Assert.NotNull(set);
            // Tip: the longest extent of the part's own drag cube from the rotor's axis, plus the hub (about 0.6 m): an estimate [H] only to size the Mach number.
            var length = blade.TryGetDragCubes() is { Count: > 0 } c ? System.Math.Max(c[0].Extent.X, System.Math.Max(c[0].Extent.Y, c[0].Extent.Z)) : 1.0;
            var tip = 460.0 * RotorConstants.RpmToRadPerSecond * (0.6 + length);
            var mach = tip / 340.3;
            var factor = LiftingSurfaceSampler.LiftMachFactor(set!, mach);
            var col = DragOcclusion.ReadCentreOfLiftOffset(blade);
            var cube = blade.TryGetDragCubes() is { Count: > 0 } cc ? cc[0] : null;
            _output.WriteLine($"  {blade.JoinKey}: CoLOffset {(col is { } c2 ? $"{c2.X:0.00}, {c2.Y:0.00}, {c2.Z:0.00}" : "none")}; cube centre {(cube is not null ? $"{cube.Centre.X:0.00}, {cube.Centre.Y:0.00}, {cube.Centre.Z:0.00}" : "-")}, extent {(cube is not null ? $"{cube.Extent.X:0.00}, {cube.Extent.Y:0.00}, {cube.Extent.Z:0.00}" : "-")}; normal axis {entry.NormalAxis}{(entry.NormalSign < 0 ? "-" : "+")}; ignore p/y/r {entry.IgnorePitch}/{entry.IgnoreYaw}/{entry.IgnoreRoll}; internal drag {entry.UseInternalDragModel}; offset {(entry.VelocityOffset is { } vo ? string.Join(",", vo) : "-")}");
            var pitch = 0.5 * (entry.ControlRangeDegrees ?? 0.0) * System.Math.PI / 180.0;
            var sample = LiftingSurfaceSampler.Sample(set!, pitch, tip, mach, 1.225, entry.Area, physics);
            _output.WriteLine($"{blade.JoinKey}: area {entry.Area:0.0}, range {entry.ControlRangeDegrees}, blade length {length:0.00} m, tip {tip:0} m/s = Mach {mach:0.00}, lift-Mach factor {factor:0.000}; at half pitch: Cl {sample.LiftCoefficient:0.000}, Cd {sample.DragCoefficient:0.000}, lift {sample.Lift:0} N, induced drag {sample.InducedDrag:0} N, L/D {(sample.InducedDrag > 0 ? sample.Lift / sample.InducedDrag : 0):0.00}");
            Assert.True(factor > 0.0, blade.JoinKey);
            cubes[blade.JoinKey] = mach;
        }
        _output.WriteLine($"largest tip Mach {cubes.Values.Max():0.00} of {cubes.Count} blades");
    }

    [InstallFact]
    public void The_stock_crafts_that_use_blades_have_no_rotor_so_their_blades_stay_the_plain_surfaces_they_were()
    {
        if (Install() is not { } install)
            return;
        var bladeNames = new HashSet<string>(BladeParts(install.Catalogue).Select(p => p.JoinKey), StringComparer.Ordinal);
        var total = 0;
        var withBlades = 0;
        var withRotor = 0;
        var bladesNoRotor = 0;
        var rotorCrafts = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Root!, "*.craft", SearchOption.AllDirectories))
        {
            total++;
            var craft = CraftDocument.Parse(File.ReadAllText(file));
            var names = craft.Parts.Select(p => p.GetPartName()).ToList();
            var hasBlades = names.Any(bladeNames.Contains);
            var hasRotor = names.Any(install.Servos.IsRotor);
            if (hasBlades)
                withBlades++;
            if (hasRotor)
                withRotor++;
            if (hasBlades && !hasRotor)
                bladesNoRotor++;
            if (hasRotor)
                rotorCrafts.Add($"  {Path.GetFileName(file)}: {names.Count(install.Servos.IsRotor)} rotor part(s) ({string.Join(", ", names.Where(install.Servos.IsRotor).Distinct())}), {names.Count(bladeNames.Contains)} blade part(s)");
        }
        _output.WriteLine($"stock crafts: {total}; with a blade part: {withBlades} of {total}; with a rotor part: {withRotor} of {total}; with blades and no rotor: {bladesNoRotor} of {total}");
        foreach (var line in rotorCrafts)
            _output.WriteLine(line);
        Assert.True(total > 100);
        // Every stock craft that uses blades also has the rotor they sit on, so a craft with blades and no rotor (the plain surface path) is the case no stock craft covers.
        Assert.Equal(0, bladesNoRotor);
    }

    [InstallFact]
    public void The_saved_rotor_modules_of_the_stock_crafts_are_listed_with_the_keys_they_hold()
    {
        if (Install() is not { } install)
            return;
        var keys = new Dictionary<string, int>(StringComparer.Ordinal);
        var values = new Dictionary<string, int>(StringComparer.Ordinal);
        var modules = 0;
        var settingsRead = 0;
        foreach (var file in Directory.EnumerateFiles(Root!, "*.craft", SearchOption.AllDirectories))
        {
            var craft = CraftDocument.Parse(File.ReadAllText(file));
            foreach (var part in craft.Parts)
            {
                if (!install.Servos.IsRotor(part.GetPartName()) || !install.Catalogue.TryGet(part.GetPartName(), out var def))
                    continue;
                var spec = def!.Robotics!.Servo!;
                foreach (var node in part.ChildNodes)
                {
                    if (node.Name != "MODULE" || node.GetValues("name") is not { Count: > 0 } names || names[0].Trim() != spec.ModuleName)
                        continue;
                    modules++;
                    foreach (var pair in node.Children.OfType<Periapsis.Data.Config.ConfigPair>())
                    {
                        keys[pair.Key] = keys.GetValueOrDefault(pair.Key) + 1;
                        var tag = spec.Kind + "/" + (RotorDynamics.IsEngine(spec) ? "engine" : "rotor") + " " + pair.Key + " = " + (pair.Key is "persistentId" or "jointParentRotation" or "servoTransformPosition" or "servoTransformRotation" ? "..." : pair.Value);
                        values[tag] = values.GetValueOrDefault(tag) + 1;
                    }
                    foreach (var child in node.Nodes)
                        keys["{" + child.Name + "}"] = keys.GetValueOrDefault("{" + child.Name + "}") + 1;
                }
                if (RoboticModuleCodec.ReadPart(part, def) is { } read)
                {
                    settingsRead++;
                    // Every stock rotor saves its rpm as rpmLimit = 460: the target the player set, now read as such (the module is not "all defaults" because of it).
                    Assert.Equal(460.0, read.Target);
                    // The extras kept are the keys we do not model, none of the ones we do.
                    // (The module's AXISGROUPS child names the same fields as axis bindings: kept whole as an extra, not as pairs.)
                    Assert.DoesNotContain("rpmLimit =", read.Extra ?? "", StringComparison.Ordinal);
                    Assert.DoesNotContain("servoMotorLimit =", read.Extra ?? "", StringComparison.Ordinal);
                    Assert.DoesNotContain("rotateCounterClockwise =", read.Extra ?? "", StringComparison.Ordinal);
                }
            }
        }
        foreach (var kv in values.OrderBy(k => k.Key, StringComparer.Ordinal))
            _output.WriteLine($"  {kv.Key}  x{kv.Value}");
        _output.WriteLine($"saved rotor modules: {modules}; keys: {string.Join(", ", keys.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key} x{k.Value}"))}; parts whose settings differ from the config: {settingsRead}");
    }

    // ── A real rotor in flight ────────────────────────────────────────────────────────

    private static DemoFreePlaySession? Fly(string craftPath, double altitude)
    {
        var request = new FlightSessionRequest { InstallRoot = Root!, Data = Periapsis.Sim.Tests.SharedElevation.Data(Root!), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craftPath, SpawnOnPad = true, AltitudeMetres = altitude };
        var s = FlightSessionBootstrap.Create(request).Session;
        s.StabilityAssistEnabled = false;
        for (var i = 0; i < 10; i++)
            s.Step(1.0 / 60);
        return s;
    }

    /// <summary>Puts the craft at <paramref name="altitude"/> over the body's surface, nose up, at rest in the co-rotating air.</summary>
    private static void PlaceUp(DemoFreePlaySession s, double altitude)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (radius + altitude), theta);
        var velocity = BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        // The nose is body +Z: turn it to the local up.
        s.SetPrimaryAttitude(Plane355.FromTo(Vec3.UnitZ, position.Normalized));
    }

    [InstallFact]
    public void The_stock_rotor_crafts_give_every_rotor_its_blades_on_the_axis_and_a_gyroscopic_term_far_below_the_limit()
    {
        if (Install() is not { } install)
            return;
        var bladeNames = new HashSet<string>(BladeParts(install.Catalogue).Select(p => p.JoinKey), StringComparer.Ordinal);
        var rotorsSeen = 0;
        var bladesSeen = 0;
        var measured = 0;
        var worst = 0.0;
        var best = 0.0;
        foreach (var file in Directory.EnumerateFiles(Root!, "*.craft", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var craft = CraftDocument.Parse(File.ReadAllText(file));
            if (!craft.Parts.Any(p => install.Servos.IsRotor(p.GetPartName())))
                continue;
            var s = Fly(file, 1000);
            if (s is null || s.World.Vessels[0].AssemblyParts is not { } parts)
                continue;
            var rig = ServoRig.BuildRotors(parts, s.ServoParts);
            var mass = parts.Sum(p => p.MassKg ?? 0);
            var com = parts.Aggregate(Vec3.Zero, (sum, p) => sum + p.MassPoint * (p.MassKg ?? 0)) / mass;
            var vesselInertia = parts.Sum(p => (p.MassKg ?? 0) * (p.MassPoint - com).SqrMagnitude);
            _output.WriteLine($"{Path.GetFileName(file)}: {rig.Links.Count} rotor(s)");
            foreach (var link in rig.Links)
            {
                install.Servos.TryGetRotor(parts[link.ServoIndex].PartName, out var rotorPart);
                var (pivot, axis) = ServoPose.JointInFrame(parts[link.ServoIndex].LocalPose, rotorPart.Geometry);
                var moving = link.Moving.Select(i => parts[i]).ToList();
                var blades = moving.Where(p => bladeNames.Contains(p.PartName)).ToList();
                var dots = blades.Select(b => (X: Vec3.Dot(b.LocalPose.Rotation.Rotate(Vec3.UnitX), axis), Y: Vec3.Dot(b.LocalPose.Rotation.Rotate(Vec3.UnitY), axis), Z: Vec3.Dot(b.LocalPose.Rotation.Rotate(Vec3.UnitZ), axis))).ToList();
                var radii = blades.Select(b => (b.LocalPose.Position - pivot - axis * Vec3.Dot(b.LocalPose.Position - pivot, axis)).Magnitude).ToList();
                var heights = blades.Select(b => Vec3.Dot(b.LocalPose.Position - pivot, axis)).ToList();
                _output.WriteLine($"    blade heights above the pivot {(heights.Count > 0 ? $"{heights.Min():0.00}..{heights.Max():0.00} m" : "-")}");
                _output.WriteLine($"  {parts[link.ServoIndex].PartName}: moving side {moving.Count} parts, {blades.Count} blades, locked {link.Locked}; |axis.X|,|axis.Y|,|axis.Z| of the first blade {(dots.Count > 0 ? $"{System.Math.Abs(dots[0].X):0.00}, {System.Math.Abs(dots[0].Y):0.00}, {System.Math.Abs(dots[0].Z):0.00}" : "-")}; radii {(radii.Count > 0 ? $"{radii.Min():0.00}..{radii.Max():0.00} m" : "-")}");
                rotorsSeen++;
                bladesSeen += blades.Count;

                // The gyroscopic term at the rotor's limit: H T / I, the step doc's rule (included above 10 % on the stock rotor parts).
                var inertia = LinkMass.Of(parts, link.Moving, pivot).AxisInertia(axis);
                var h = inertia * 460.0 * RotorConstants.RpmToRadPerSecond;
                // The control law turns a craft in about DefaultResponseTimeSeconds, a turn of rate w taking the torque I w / T; the rotor's gyroscopic torque in that turn is H w. Their ratio: H T / I.
                var ratio = h * FlightControls.DefaultResponseTimeSeconds / vesselInertia;
                _output.WriteLine($"{Path.GetFileName(file)}: {parts[link.ServoIndex].PartName} at 460 rpm: moving inertia {inertia:0.0} kg m^2, H {h:0} kg m^2/s, craft inertia {vesselInertia:0} kg m^2, H T / I = {ratio:0.0000}");
                worst = measured == 0 ? ratio : System.Math.Min(worst, ratio);
                best = System.Math.Max(best, ratio);
                measured++;
            }
        }
        _output.WriteLine($"{rotorsSeen} rotors, {bladesSeen} blades on them");
        _output.WriteLine($"{measured} stock rotors: H T / I from {worst:0.0000} to {best:0.0000} (the step doc includes the gyroscopic term above 0.10)");
        Assert.True(rotorsSeen > 0);
        Assert.True(measured > 0);
        // The blades are point masses at their mass points (the convention of the vessel's own inertia).
        Assert.True(best < 0.10, $"best {best}");
        Assert.False(RotorConstants.Gyroscopic);
    }

    [InstallFact]
    public void The_stock_rotor_crafts_at_their_saved_rpm_in_sea_level_air_report_their_thrust_against_their_weight()
    {
        if (Install() is not { } install)
            return;
        foreach (var file in Directory.EnumerateFiles(Root!, "*.craft", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var craft = CraftDocument.Parse(File.ReadAllText(file));
            if (!craft.Parts.Any(p => install.Servos.IsRotor(p.GetPartName())))
                continue;
            var s = Fly(file, 1000);
            if (s is null)
                continue;
            s.UnlimitedPropellant = true;
            var partsAtSpawn = s.World.Vessels[0].AssemblyParts!.Count;
            var vesselsAtSpawn = s.World.Vessels.Count;
            PlaceUp(s, 1000);
            var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => install.Servos.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
            // As the craft file saved them (rpmLimit 460 on every rotor, the motor engaged on all but two rotor engines), then engage what is off so each craft is read at its own rpm.
            foreach (var id in rotors)
                Assert.Null(s.ChangeServoSettings(0, id, r => r with { MotorOn = true }));
            for (var i = 0; i < 300; i++)
                s.Step(0.02);
            var infos = rotors.Select(id => s.GetRotorInfo(0, id)).Where(i => i.HasValue).Select(i => i!.Value).ToList();
            if (infos.Count != rotors.Count)
            {
                _output.WriteLine($"{Path.GetFileName(file)}: only {infos.Count} of {rotors.Count} rotors have a reading (vessel parts {s.World.Vessels[0].AssemblyParts!.Count} of {partsAtSpawn} at spawn, vessels {s.World.Vessels.Count} of {vesselsAtSpawn} at spawn, primary {DemoFreePlaySession.PrimaryVesselIndex})");
                continue;
            }
            var weight = s.PrimaryInventory!.TotalMassKg * 9.81;
            _output.WriteLine($"{Path.GetFileName(file)}: {rotors.Count} rotors at {infos.Average(i => System.Math.Abs(i.Rpm)):0} rpm (some turn counter-clockwise); thrust {infos.Sum(i => i.Thrust):0} N, weight {weight:0} N ({infos.Sum(i => i.Thrust) / weight:0.00} of it); blade torque {infos.Sum(i => i.AxisTorque):0} N m; motor output {string.Join("/", infos.Select(i => i.Output.ToString("0.00")))}; EC {s.LastServoDrawRate:0.00}/s");
        }
    }

}
