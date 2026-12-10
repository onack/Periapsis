// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Covers <see cref="VesselAeroSampler"/>: the part-name↔drag-cube-url join (against the real
/// catalogue), the rotation composition order (against a fixture chosen so a swapped order gives a
/// provably different answer), and net-torque direction for hand-built two-part fixtures
/// (docs/plans/020-vessel-attitude-dynamics-task.md Block 3).
/// </summary>
public class VesselAeroSamplerTests
{
    // --- shared fixtures --------------------------------------------------------------------

    private static PhysicsConfig Physics() => DragCubeSamplerTests.Fixture();

    /// <summary>
    /// A drag cube whose only nonzero faces are the X pair (indices 0/1), both given the same area
    /// scaled by <paramref name="scale"/>. Used so a purely-X airflow produces a force whose magnitude
    /// is controlled by <paramref name="scale"/> alone, with no other axis contributing.
    /// </summary>
    private static DragCube XOnlyCube(double scale, Vec3d? centre = null) => new(
        "Default",
        new[]
        {
            new DragCubeFace(scale, 0.8, 0.5), // +X
            new DragCubeFace(scale, 0.8, 0.5), // -X
            new DragCubeFace(0, 0, 0),         // +Y
            new DragCubeFace(0, 0, 0),         // -Y
            new DragCubeFace(0, 0, 0),         // +Z
            new DragCubeFace(0, 0, 0),         // -Z
        },
        centre ?? new Vec3d(0, 0, 0),
        new Vec3d(1, 1, 1));

    private static PartDragCubes SingleVariant(string url, DragCube cube) =>
        new(url, new[] { cube });

    // --- Part-name <-> drag-cube-url join (real catalogue) ----------------------------------

    /// <summary>
    /// The reference install root (containing <c>GameData</c>/<c>Physics.cfg</c>/<c>PartDatabase.cfg</c>
    /// directly), derived from <c>KspCorpus</c>'s discovery — never hardcoded, per CLAUDE.md.
    /// </summary>
    private static string? ReferenceInstallRoot
    {
        get
        {
            var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
            if (dataDir is null)
                return null;

            foreach (var candidate in new[] { dataDir, Path.GetDirectoryName(dataDir) })
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                if (File.Exists(Path.Combine(candidate!, "Physics.cfg")) &&
                    File.Exists(Path.Combine(candidate!, "PartDatabase.cfg")))
                    return candidate;
            }

            return null;
        }
    }

    /// <summary>
    /// The join this type's remarks describe (last <c>url</c> segment, dot-normalized) is checked here
    /// against the real, independently-parsed <see cref="PartCatalogue"/> (built from every <c>.cfg</c>
    /// under <c>GameData</c>) rather than against the hand-built fixtures elsewhere in this file, which
    /// use synthetic names that would trivially "match" regardless of whether the join convention is
    /// actually right. Reports matched/total per the project's denominator discipline; returns early
    /// (no assertion) when no reference install is present on this machine.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void ResolveByPartName_join_matches_the_real_catalogue_for_almost_every_part()
    {
        var installRoot = ReferenceInstallRoot;
        if (installRoot is null)
            return;

        var dragCubes = DragCubeSet.ParseFile(Path.Combine(installRoot, "PartDatabase.cfg"));
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(installRoot, "GameData"));

        var byPartName = VesselAeroSampler.ResolveByPartName(dragCubes);

        var matched = byPartName.Keys.Count(k => catalogue.ByName.ContainsKey(k));
        var total = byPartName.Count;

        Assert.True(total > 0, "No drag-cube entries resolved to a join key at all.");
        Assert.True(
            matched > 0,
            $"matched {matched} of {total} drag-cube parts against the real catalogue — a zero " +
            "match count here would silently zero every torque contribution (the failure mode " +
            "the task doc calls out).");

        // The join is expected to hold for nearly every part (it's derived from a structural fact
        // about PartDatabase.cfg's url convention, not a heuristic) — report the actual fraction
        // rather than asserting a specific magic number, per the project's denominator discipline.
        var fraction = (double)matched / total;
        Assert.True(
            fraction >= 0.9,
            $"matched {matched} of {total} ({fraction:P1}) — expected the url-last-segment join to " +
            "hold for nearly every part; investigate the shortfall rather than lowering this bound.");
    }

    [Theory]
    [InlineData("Squad/Parts/Command/mk1pod_v2/mk1Pod_v2/mk1pod_v2", "mk1pod_v2")]
    [InlineData("Test/dotted.name_1", "dotted_name_1")]
    public void UrlToPartName_takes_the_last_segment_and_normalizes_dots(string url, string expected)
    {
        Assert.Equal(expected, VesselAeroSampler.UrlToPartName(url));
    }

    [Fact]
    public void ResolveByPartName_first_occurrence_wins_on_duplicate_derived_key()
    {
        var set = new DragCubeSet(
            new[]
            {
                SingleVariant("A/first/dup", XOnlyCube(1)),
                SingleVariant("B/second/dup", XOnlyCube(2)),
            },
            totalCubeLines: 2,
            rejections: Array.Empty<string>());

        var byPartName = VesselAeroSampler.ResolveByPartName(set);

        Assert.Single(byPartName);
        Assert.Equal("A/first/dup", byPartName["dup"].Url);
    }

    // --- Rotation composition order ----------------------------------------------------------

    /// <summary>
    /// Plan 048: a stack part flying nose-first (body +Z) must meet the air with its cube's +Y end
    /// face. Body-frame poses are conjugated into the body basis, so an identity assembly rotation
    /// stays identity; without the basis step the sampler read the flow as part +Z and scored a side
    /// face, which made ascent drag independent of flow direction and of occlusion.
    /// </summary>
    [Fact]
    public void Nose_first_flight_meets_the_cube_on_its_plus_Y_face()
    {
        var physics = Physics();
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(0, 1, 1);
        faces[2] = new DragCubeFace(1.0, 1, 1); // +Y only
        var cube = new DragCube("Default", faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
        var byPartName = new Dictionary<string, PartDragCubes> { ["stack"] = SingleVariant("Test/stack", cube) };

        var assemblyPart = new CraftAssemblyPart("stack_1", "stack", new Pose(Vec3.Zero, Quat.Identity), MassKg: 1.0);
        var bodyPart = assemblyPart with { LocalPose = CraftAssembly.AssemblyToBodyPose(assemblyPart.LocalPose) };

        var noseFirst = VesselAeroSampler.Sample(
            Quat.Identity, new Vec3(0, 0, 100), mach: 0.3, density: 1.0, new[] { bodyPart }, byPartName, physics);
        var sideways = VesselAeroSampler.Sample(
            Quat.Identity, new Vec3(100, 0, 0), mach: 0.3, density: 1.0, new[] { bodyPart }, byPartName, physics);

        Assert.True(noseFirst.DragForce.Magnitude > 0, "nose-first flow must hit the +Y face");
        Assert.True(noseFirst.DragForce.Z < 0, "drag opposes the flight direction");
        Assert.True(sideways.DragForce.Magnitude < noseFirst.DragForce.Magnitude * 0.1);
    }

    /// <summary>
    /// Targeted regression test for the composition-order warning in the task doc: with a non-identity
    /// vessel orientation AND a non-identity, non-commuting part rotation, composing
    /// <c>orientation * part.LocalPose.Rotation</c> (this type's documented convention) gives a
    /// different net torque than the swapped order <c>part.LocalPose.Rotation * orientation</c> would.
    /// Asserts <see cref="VesselAeroSampler.Sample"/> matches the documented order and not the swapped
    /// one, so an accidental swap in a future edit is caught here rather than silently producing "a
    /// plausible-looking but wrong rotation" (the task doc's own phrasing).
    /// </summary>
    [Fact]
    public void Sample_composes_orientation_then_part_rotation_not_the_reverse()
    {
        var physics = Physics();

        // Non-commuting 90-degree rotations about different axes.
        var orientation = Quat.FromAxisAngle(Vec3.UnitZ, System.Math.PI / 2);
        var partRotation = Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI / 2);

        // Off-centre cube (nonzero DragCubeSample.Torque contribution) so the transform-back direction
        // is observable in the net torque, not just in force direction (which is always antiparallel to
        // velocity regardless of which rotation convention is used, so it can't discriminate order).
        var cube = XOnlyCube(scale: 3, centre: new Vec3d(0, 0.4, 0));
        var partCubes = SingleVariant("Test/order-probe", cube);
        var byPartName = new Dictionary<string, PartDragCubes> { ["orderProbe"] = partCubes };

        var part = new CraftAssemblyPart(
            "orderProbe_1", "orderProbe", new Pose(new Vec3(2, 0, 0), partRotation), MassKg: 1.0);
        var parts = new[] { part };

        var velocity = new Vec3(-50, 0, 0);

        var actual = VesselAeroSampler.Sample(
            orientation, velocity, mach: 0.3, density: 1.0, parts, byPartName, physics);

        // Manually reproduce the documented convention (correct order) end to end. The trailing
        // body basis takes body-basis part axes to the cube's own axes (plan 048 frame fix).
        var correctTransform = orientation * partRotation * CraftAssembly.AssemblyToBodyBasis;
        var vPartCorrect = correctTransform.Inverse.Rotate(velocity);
        var sampleCorrect = DragCubeSampler.Sample(cube, vPartCorrect, velocity.Magnitude, 0.3, 1.0, physics);
        var forceCorrect = correctTransform.Rotate(sampleCorrect.Force);
        var torqueCorrect =
            Vec3.Cross(part.LocalPose.Position, forceCorrect) + correctTransform.Rotate(sampleCorrect.Torque);

        // And the swapped-order alternative the task doc warns against.
        var swappedTransform = partRotation * orientation * CraftAssembly.AssemblyToBodyBasis;
        var vPartSwapped = swappedTransform.Inverse.Rotate(velocity);
        var sampleSwapped = DragCubeSampler.Sample(cube, vPartSwapped, velocity.Magnitude, 0.3, 1.0, physics);
        var forceSwapped = swappedTransform.Rotate(sampleSwapped.Force);
        var torqueSwapped =
            Vec3.Cross(part.LocalPose.Position, forceSwapped) + swappedTransform.Rotate(sampleSwapped.Torque);

        // Sanity check the fixture actually discriminates: the two candidate conventions must disagree.
        var candidatesDiffer =
            System.Math.Abs(torqueCorrect.X - torqueSwapped.X) > 1e-9 ||
            System.Math.Abs(torqueCorrect.Y - torqueSwapped.Y) > 1e-9 ||
            System.Math.Abs(torqueCorrect.Z - torqueSwapped.Z) > 1e-9;
        Assert.True(candidatesDiffer, "fixture does not discriminate composition order — strengthen it");

        Assert.Equal(torqueCorrect.X, actual.NetTorque.X, 9);
        Assert.Equal(torqueCorrect.Y, actual.NetTorque.Y, 9);
        Assert.Equal(torqueCorrect.Z, actual.NetTorque.Z, 9);

        Assert.False(
            System.Math.Abs(torqueSwapped.X - actual.NetTorque.X) < 1e-9 &&
            System.Math.Abs(torqueSwapped.Y - actual.NetTorque.Y) < 1e-9 &&
            System.Math.Abs(torqueSwapped.Z - actual.NetTorque.Z) < 1e-9,
            "Sample's net torque matches the swapped composition order, not the documented one.");
    }

    // --- Fore/aft two-part torque direction ---------------------------------------------------

    private static IReadOnlyDictionary<string, PartDragCubes> ForeAftDragCubes(double foreScale, double aftScale) =>
        new Dictionary<string, PartDragCubes>
        {
            ["fore"] = SingleVariant("Test/fore", XOnlyCube(foreScale)),
            ["aft"] = SingleVariant("Test/aft", XOnlyCube(aftScale)),
        };

    private static CraftAssemblyPart[] ForeAftParts() =>
        new[]
        {
            new CraftAssemblyPart("fore_1", "fore", new Pose(new Vec3(0, 0, 5), Quat.Identity), MassKg: 1.0),
            new CraftAssemblyPart("aft_1", "aft", new Pose(new Vec3(0, 0, -5), Quat.Identity), MassKg: 1.0),
        };

    /// <summary>
    /// Asymmetric drag distribution (fore part has more drag area than aft) under crossflow (velocity
    /// perpendicular to the fore/aft axis, i.e. an angle-of-attack scenario): the net torque must be
    /// nonzero, and its sign must match which side carries more drag — this is the plan's actual
    /// acceptance test for "the net torque direction is correct."
    /// </summary>
    [Fact]
    public void Asymmetric_fore_aft_drag_produces_torque_toward_the_low_drag_side_and_equal_drag_nets_to_zero()
    {
        var physics = Physics();
        var parts = ForeAftParts();
        var dragCubes = ForeAftDragCubes(foreScale: 5.0, aftScale: 1.0);

        // Crossflow: perpendicular to the fore(+Z)/aft(-Z) axis, so drag force lies along X and the
        // lever arm (along Z) produces a torque about Y — pure "weathervaning" geometry.
        var velocity = new Vec3(100, 0, 0);

        var result = VesselAeroSampler.Sample(
            Quat.Identity, velocity, mach: 0.3, density: 1.0, parts, dragCubes, physics);

        Assert.True(result.NetTorque.Magnitude > 1e-6, "expected a nonzero net torque");
        // Fore has more drag area, so more force opposing +X velocity acts at +Z (ahead of CoM) than
        // at -Z (aft): the derivation in this test file's own worked example gives net torque_y < 0
        // when the fore side dominates.
        Assert.True(
            result.NetTorque.Y < 0,
            $"expected torque_y < 0 (fore side, more drag, dominates), got {result.NetTorque}");
        // No torque component should appear on the axis collinear with the lever arm.
        Assert.Equal(0, result.NetTorque.Z, 9);

        // Equal fore/aft drag areas: the two parts' contributions (near-)cancel.
        var equal = VesselAeroSampler.Sample(
            Quat.Identity, velocity, mach: 0.3, density: 1.0, parts, ForeAftDragCubes(foreScale: 3.0, aftScale: 3.0), physics);
        Assert.Equal(0, equal.NetTorque.X, 9);
        Assert.Equal(0, equal.NetTorque.Y, 9);
        Assert.Equal(0, equal.NetTorque.Z, 9);
    }

    // --- Misc / no-match behaviour ------------------------------------------------------------

    [Fact]
    public void Unmatched_part_contributes_nothing_not_an_error()
    {
        var physics = Physics();
        var parts = new[]
        {
            new CraftAssemblyPart("mystery_1", "mysteryPart", new Pose(new Vec3(0, 0, 1), Quat.Identity), MassKg: 1.0),
        };
        var byPartName = new Dictionary<string, PartDragCubes>(); // empty: nothing resolves

        var result = VesselAeroSampler.Sample(
            Quat.Identity, new Vec3(100, 0, 0), mach: 0.3, density: 1.0, parts, byPartName, physics);

        Assert.Equal(Vec3.Zero, result.NetForce);
        Assert.Equal(Vec3.Zero, result.NetTorque);
    }

    [Fact]
    public void Zero_speed_or_vacuum_produces_no_force_or_torque()
    {
        var physics = Physics();
        var parts = ForeAftParts();
        var dragCubes = ForeAftDragCubes(5.0, 1.0);

        var zeroSpeed = VesselAeroSampler.Sample(
            Quat.Identity, Vec3.Zero, mach: 0, density: 1.0, parts, dragCubes, physics);
        Assert.Equal(VesselAeroResult.Zero, zeroSpeed);

        var vacuum = VesselAeroSampler.Sample(
            Quat.Identity, new Vec3(100, 0, 0), mach: 0.3, density: 0, parts, dragCubes, physics);
        Assert.Equal(VesselAeroResult.Zero, vacuum);
    }
}
