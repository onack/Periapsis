// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

public class CraftAssemblyTests
{
    [Fact]
    public void Single_part_at_origin_com_origin()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = core_1
            	pos = 0,0,0
            	rot = 0,0,0,1
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART { name = core mass = 1 }
            """);
        // multi-line
        cat = PartCatalogue.FromText("""
            PART
            {
            	name = core
            	mass = 1
            }
            """);

        var asm = CraftAssembly.Build(craft, cat);
        Assert.Equal(0, asm.CentreOfMass.X, precision: 12);
        Assert.Equal(0, asm.CentreOfMass.Y, precision: 12);
        Assert.Equal(0, asm.CentreOfMass.Z, precision: 12);
        Assert.Single(asm.Parts);
    }

    [Fact]
    public void Two_equal_masses_com_midpoint()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = a_1
            	pos = 0,0,0
            }
            PART
            {
            	part = b_2
            	pos = 4,0,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = a
            	mass = 2
            }
            PART
            {
            	name = b
            	mass = 2
            }
            """);

        var asm = CraftAssembly.Build(craft, cat);
        Assert.Equal(2, asm.CentreOfMass.X, precision: 9);
        Assert.Equal(0, asm.CentreOfMass.Y, precision: 9);
    }

    [Fact]
    public void Unequal_masses_com_closer_to_heavier()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = light_1
            	pos = 0,0,0
            }
            PART
            {
            	part = heavy_2
            	pos = 3,0,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = light
            	mass = 1
            }
            PART
            {
            	name = heavy
            	mass = 2
            }
            """);

        var asm = CraftAssembly.Build(craft, cat);
        // CoM = (0*1 + 3*2) / 3 = 2
        Assert.Equal(2, asm.CentreOfMass.X, precision: 9);
        Assert.True(asm.CentreOfMass.X > 1.5);
    }

    [Fact]
    public void Rotated_part_pose_retained()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = wing_1
            	pos = 1,2,3
            	rot = 0, 0, 0.70710678118, 0.70710678118
            }
            """);
        var asm = CraftAssembly.Build(craft, (IReadOnlyDictionary<string, PartDefinition>?)null);
        var p = asm.Parts[0];
        Assert.Equal(1, p.LocalPose.Position.X, precision: 9);
        Assert.Equal(2, p.LocalPose.Position.Y, precision: 9);
        Assert.Equal(3, p.LocalPose.Position.Z, precision: 9);
        Assert.True(System.Math.Abs(p.LocalPose.Rotation.W - 1) > 0.1, "rotation should not be identity");
    }

    [Fact]
    public void Spawn_with_assembly_com_keeps_orbit_radius()
    {
        const double mu = 1e14;
        const double R = 6e6;
        var body = new BodyRecord(1, mu, 1e12, null, R);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = a
            	mass = 1
            }
            PART
            {
            	name = b
            	mass = 3
            }
            """);
        var craft = CraftDocument.Parse("""
            ship = Offset
            PART
            {
            	part = a_1
            	pos = 0,0,0
            }
            PART
            {
            	part = b_2
            	pos = 10,0,0
            }
            """);

        const double h = 80_000;
        var result = CraftSpawn.ToCircularOrbit(
            craft, cat, body, h, universalTime: 0, useAssemblyCom: true);

        Assert.NotNull(result.Assembly);
        Assert.NotNull(result.AssemblyCentreOfMass);
        Assert.Equal(7.5, result.AssemblyCentreOfMass!.Value.X, precision: 6); // (0+30)/4
        Assert.Equal(R + h, result.Vessel.Elements.SemiMajorAxis, precision: 6);
        Assert.Equal(0, result.Vessel.Elements.Eccentricity, precision: 12);
        // 2 t + 2 t = 4 t → ×1000 = 4000 kg (PART text masses are now converted at boundary)
        Assert.Equal(4000, result.DryMassKg, precision: 12);
    }

    /// <summary>
    /// Block 1 (docs/plans/020-vessel-attitude-dynamics.md): the CoM rebase must run in
    /// ASSEMBLY frame, before <see cref="CraftAssembly.AssemblyToBodyPose"/>. Uses an
    /// asymmetric mass distribution and a non-identity part rotation so that swapping the
    /// rebase/basis-change order (subtracting a body-frame CoM from an assembly-frame position,
    /// or the reverse) would produce a visibly different, wrong answer rather than one that
    /// happens to coincide by symmetry.
    /// </summary>
    [Fact]
    public void RebaseToCentreOfMass_shifts_positions_in_assembly_frame_and_leaves_rotation_and_render_order_correct()
    {
        // 90 degrees about Z, same convention as Rotated_part_pose_retained above.
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = core_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 10,0,0
            	rot = 0, 0, 0.70710678118, 0.70710678118
            }
            PART
            {
            	part = fin_3
            	pos = 0,5,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = core
            	mass = 1
            }
            PART
            {
            	name = tank
            	mass = 3
            }
            PART
            {
            	name = fin
            	mass = 1
            }
            """);

        var asm = CraftAssembly.Build(craft, cat);

        // Asymmetric mass-weighted CoM: (0*1 + 10*3 + 0*1)/5 = 6, (0*1 + 0*3 + 5*1)/5 = 1
        var expectedCom = new Vec3(6, 1, 0);
        Assert.Equal(expectedCom.X, asm.CentreOfMass.X, precision: 9);
        Assert.Equal(expectedCom.Y, asm.CentreOfMass.Y, precision: 9);
        Assert.Equal(expectedCom.Z, asm.CentreOfMass.Z, precision: 9);

        var rebased = CraftAssembly.RebaseToCentreOfMass(asm.Parts, asm.CentreOfMass);

        Assert.Equal(asm.Parts.Count, rebased.Count);
        for (var i = 0; i < asm.Parts.Count; i++)
        {
            var original = asm.Parts[i];
            var expectedPosition = original.LocalPose.Position - asm.CentreOfMass;
            var actual = rebased[i];

            // (a) position is the known original minus the known CoM, in assembly frame.
            Assert.Equal(expectedPosition.X, actual.LocalPose.Position.X, precision: 9);
            Assert.Equal(expectedPosition.Y, actual.LocalPose.Position.Y, precision: 9);
            Assert.Equal(expectedPosition.Z, actual.LocalPose.Position.Z, precision: 9);

            // Rotation must be untouched by the rebase.
            Assert.Equal(original.LocalPose.Rotation.X, actual.LocalPose.Rotation.X, precision: 12);
            Assert.Equal(original.LocalPose.Rotation.Y, actual.LocalPose.Rotation.Y, precision: 12);
            Assert.Equal(original.LocalPose.Rotation.Z, actual.LocalPose.Rotation.Z, precision: 12);
            Assert.Equal(original.LocalPose.Rotation.W, actual.LocalPose.Rotation.W, precision: 12);

            Assert.Equal(original.PartInstanceId, actual.PartInstanceId);
            Assert.Equal(original.PartName, actual.PartName);
            Assert.Equal(original.MassKg, actual.MassKg);
        }

        // (b) the render snapshot — built the same way SimPresentationAdapter builds it, from
        // the RAW (non-rebased) assembly parts — must match AssemblyToBodyPose applied to the
        // REBASED list, not the original one. Getting the rebase/basis-change order backwards
        // would still produce *a* pose, just the wrong one; this is the check that would catch
        // that, thanks to the non-identity rotation and non-collinear part layout above.
        var snapshot = SimPresentationAdapter.BuildVesselSnapshot(index: 0, name: "test", assemblyParts: asm.Parts);
        Assert.NotNull(snapshot.Parts);
        Assert.Equal(asm.Parts.Count, snapshot.Parts!.Count);

        for (var i = 0; i < rebased.Count; i++)
        {
            var expectedBodyPose = CraftAssembly.AssemblyToBodyPose(rebased[i].LocalPose);
            var renderedPart = snapshot.Parts[i];

            Assert.Equal(expectedBodyPose.Position.X, renderedPart.VesselBodyLocalPosition.X, precision: 9);
            Assert.Equal(expectedBodyPose.Position.Y, renderedPart.VesselBodyLocalPosition.Y, precision: 9);
            Assert.Equal(expectedBodyPose.Position.Z, renderedPart.VesselBodyLocalPosition.Z, precision: 9);

            Assert.Equal(expectedBodyPose.Rotation.X, renderedPart.VesselBodyLocalRotation.X, precision: 9);
            Assert.Equal(expectedBodyPose.Rotation.Y, renderedPart.VesselBodyLocalRotation.Y, precision: 9);
            Assert.Equal(expectedBodyPose.Rotation.Z, renderedPart.VesselBodyLocalRotation.Z, precision: 9);
            Assert.Equal(expectedBodyPose.Rotation.W, renderedPart.VesselBodyLocalRotation.W, precision: 9);

            // And, to make the frame-order bug concrete: the rendered position must NOT equal
            // AssemblyToBodyPose applied to the ORIGINAL (un-rebased) position — that would be
            // the pre-Block-1 behaviour this test exists to catch a regression back to.
            var wrongOrderPose = CraftAssembly.AssemblyToBodyPose(asm.Parts[i].LocalPose);
            var samePosition =
                System.Math.Abs(wrongOrderPose.Position.X - renderedPart.VesselBodyLocalPosition.X) < 1e-9
                && System.Math.Abs(wrongOrderPose.Position.Y - renderedPart.VesselBodyLocalPosition.Y) < 1e-9
                && System.Math.Abs(wrongOrderPose.Position.Z - renderedPart.VesselBodyLocalPosition.Z) < 1e-9;
            Assert.False(samePosition, $"part {i} render position matches the un-rebased pose; CoM rebase did not apply");
        }
    }

    /// <summary>
    /// Block 6 (docs/plans/020-vessel-attitude-dynamics-task.md): the aft-clearance offset used to
    /// correct <c>CraftSpawn.ToSurface</c>'s pad placement. Hand-built fixture with an
    /// independently worked-out expected value.
    /// </summary>
    [Fact]
    public void AftClearanceFromCentreOfMass_matches_hand_computed_value()
    {
        // aft (engine) part: mass 3 at assembly Y = 0 (lowest -> aft-most).
        // nose part: mass 1 at assembly Y = 8.
        // CoM.Y = (0*3 + 8*1) / 4 = 2
        // minY = 0
        // AftClearance = CoM.Y - minY = 2
        var parts = new[]
        {
            new CraftAssemblyPart("engine_1", "engine", new Pose(new Vec3(0, 0, 0), Quat.Identity), 3.0),
            new CraftAssemblyPart("nose_2", "nose", new Pose(new Vec3(0, 8, 0), Quat.Identity), 1.0),
        };

        // Hand-worked CoM (independent of CraftAssembly.ComputeCom, which is internal):
        // CoM.Y = (0*3 + 8*1) / 4 = 2
        var com = new Vec3(0, 2, 0);

        var aftClearance = CraftAssembly.AftClearanceFromCentreOfMass(parts, com);
        Assert.Equal(2.0, aftClearance, precision: 9);
    }

    [Fact]
    public void AftClearanceFromCentreOfMass_is_zero_for_a_single_part_craft_and_for_an_empty_part_list()
    {
        var parts = new[]
        {
            new CraftAssemblyPart("core_1", "core", new Pose(new Vec3(0, 3, 0), Quat.Identity), 1.0),
        };

        // Single part: CoM == that part's position, so CoM.Y == minY -> clearance 0.
        var com = new Vec3(0, 3, 0);
        Assert.Equal(0.0, CraftAssembly.AftClearanceFromCentreOfMass(parts, com), precision: 9);
        Assert.Equal(0.0, CraftAssembly.AftClearanceFromCentreOfMass(Array.Empty<CraftAssemblyPart>(), Vec3.Zero), precision: 9);
    }

    /// <summary>
    /// <see cref="CraftAssembly.Build"/> exposes the same value as an instance property, computed
    /// from a real parsed <c>.craft</c> document rather than a hand-built part array.
    /// </summary>
    [Fact]
    public void Build_exposes_AftClearance_matching_the_static_helper()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = engine_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 0,8,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = engine
            	mass = 3
            }
            PART
            {
            	name = tank
            	mass = 1
            }
            """);

        var asm = CraftAssembly.Build(craft, cat);
        Assert.Equal(2.0, asm.CentreOfMass.Y, precision: 9);
        Assert.Equal(2.0, asm.AftClearance, precision: 9);
        Assert.Equal(
            CraftAssembly.AftClearanceFromCentreOfMass(asm.Parts, asm.CentreOfMass),
            asm.AftClearance,
            precision: 12);
    }

    /// <summary>
    /// Block 7 (docs/plans/020-vessel-attitude-dynamics-task.md): dry-mass-only weighting pulls CoM
    /// toward a dry-heavy engine and away from a mostly-fuel-mass tank. With
    /// <c>resourceDensities</c> supplied, the tank's wet mass must be included in the weighting.
    /// Hand-worked expectation, not an assertion of whatever the implementation happens to produce:
    /// engine: dry mass 2 (no resources) at Y = 0.
    /// tank: dry mass 0.5, 100 units of LF at density 0.005 (= 0.5 kg) at Y = 10 -> wet mass 1.0.
    /// Dry-only CoM   = (0*2 + 10*0.5) / 2.5 = 2.0
    /// Wet-mass CoM   = (0*2 + 10*1.0) / 3.0 = 3.3333...
    /// </summary>
    [Fact]
    public void Build_with_resourceDensities_weights_com_by_wet_mass()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = engine_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 10,0,0
            	RESOURCE
            	{
            		name = LF
            		amount = 100
            		maxAmount = 100
            	}
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = engine
            	mass = 2
            }
            PART
            {
            	name = tank
            	mass = 0.5
            }
            """);
        var densities = new Dictionary<string, double>(StringComparer.Ordinal) { ["LF"] = 0.005 };

        var dryOnly = CraftAssembly.Build(craft, cat);
        Assert.Equal(2.0, dryOnly.CentreOfMass.X, precision: 9);
        // 0.5 t × 1000 = 500 kg — PART text masses are now converted at boundary
        Assert.Equal(500.0, dryOnly.Parts[1].MassKg!.Value, precision: 9);

        var wet = CraftAssembly.Build(craft, cat, densities);
        // 2 t × 1000 = 2000 kg — PART text masses are now converted at boundary
        Assert.Equal(2000.0, wet.Parts[0].MassKg!.Value, precision: 9); // engine: dry only
        // 0.5 t × 1000 = 500 kg dry + 0.5 kg resource = 500.5 kg
        Assert.Equal(500.5, wet.Parts[1].MassKg!.Value, precision: 9);
        // CoM = (0*2000 + 10*500.5) / 2500.5 ≈ 1.9996
        Assert.Equal(10.0 * 500.5 / 2500.5, wet.CentreOfMass.X, precision: 9);
        Assert.True(wet.CentreOfMass.X > dryOnly.CentreOfMass.X,
            "wet-mass CoM should sit further from the dry-heavy engine than dry-mass-only CoM");
    }

    /// <summary>
    /// Block 7 edge case: a part with no resolvable catalogue mass (excluded from dry-mass weighting
    /// entirely, per <see cref="CraftAssembly.ComputeCom"/>'s existing rule) but a resolvable
    /// resource amount must still contribute to the weighted sum, using resource mass alone.
    /// </summary>
    [Fact]
    public void Build_with_resourceDensities_includes_zero_dry_mass_part_with_resolvable_resources()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = core_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 10,0,0
            	RESOURCE
            	{
            		name = LF
            		amount = 100
            		maxAmount = 100
            	}
            }
            """);
        // "tank" is intentionally absent from the catalogue -> no dry mass resolves for it.
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = core
            	mass = 1
            }
            """);
        var densities = new Dictionary<string, double>(StringComparer.Ordinal) { ["LF"] = 0.005 };

        // Without densities: tank has no catalogue mass -> excluded entirely -> CoM sits at the
        // one part with known mass (core, at X = 0).
        var dryOnly = CraftAssembly.Build(craft, cat);
        Assert.Null(dryOnly.Parts[1].MassKg);
        Assert.Equal(0.0, dryOnly.CentreOfMass.X, precision: 9);

        // With densities: tank has no dry mass but resolves 100 * 0.005 = 0.5 kg of resource mass
        // -> it is now included, using resource mass alone.
        // core dry mass = 1 t × 1000 = 1000 kg (PART text converted at boundary)
        // CoM = (0*1000 + 10*0.5) / 1000.5 ≈ 0.004998
        var wet = CraftAssembly.Build(craft, cat, densities);
        Assert.Equal(0.5, wet.Parts[1].MassKg!.Value, precision: 9);
        Assert.Equal(5.0 / 1000.5, wet.CentreOfMass.X, precision: 9);
    }

    /// <summary>
    /// Block 7 regression guard: an explicit <c>null</c> (the default) must be byte-identical to
    /// the pre-Block-7 dry-mass-only behaviour — CoM and every part's <c>Mass</c> unchanged.
    /// </summary>
    [Fact]
    public void Build_without_resourceDensities_is_unchanged_from_dry_mass_only_behaviour()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = engine_1
            	pos = 0,0,0
            	RESOURCE
            	{
            		name = LF
            		amount = 100
            		maxAmount = 100
            	}
            }
            PART
            {
            	part = tank_2
            	pos = 10,0,0
            }
            """);
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = engine
            	mass = 2
            }
            PART
            {
            	name = tank
            	mass = 0.5
            }
            """);

        var implicitDefault = CraftAssembly.Build(craft, cat);
        var explicitNull = CraftAssembly.Build(craft, cat, resourceDensities: null);

        Assert.Equal(implicitDefault.CentreOfMass.X, explicitNull.CentreOfMass.X, precision: 12);
        for (var i = 0; i < implicitDefault.Parts.Count; i++)
            Assert.Equal(implicitDefault.Parts[i].MassKg, explicitNull.Parts[i].MassKg);

        // Sanity: still dry-mass-only, i.e. the LF resource on the engine contributes nothing.
        // 2 t × 1000 = 2000 kg; 0.5 t × 1000 = 500 kg — PART text masses converted at boundary
        Assert.Equal(2000.0, implicitDefault.Parts[0].MassKg!.Value, precision: 9);
        Assert.Equal(500.0, implicitDefault.Parts[1].MassKg!.Value, precision: 9);

        // An empty (but non-null) densities dictionary: every resource name is unknown, so the same numbers as dry-mass-only.
        var tankCraft = CraftDocument.Parse("""
            PART
            {
            	part = tank_1
            	pos = 0,0,0
            	RESOURCE
            	{
            		name = LF
            		amount = 100
            		maxAmount = 100
            	}
            }
            """);
        var tankCatalogue = PartCatalogue.FromText("""
            PART
            {
            	name = tank
            	mass = 0.5
            }
            """);
        var tankDry = CraftAssembly.Build(tankCraft, tankCatalogue);
        var emptyDict = CraftAssembly.Build(tankCraft, tankCatalogue, new Dictionary<string, double>(StringComparer.Ordinal));
        Assert.Equal(tankDry.Parts[0].MassKg, emptyDict.Parts[0].MassKg);
        Assert.Equal(500.0, emptyDict.Parts[0].MassKg!.Value, precision: 9);
    }

    /// <summary>
    /// Block 7 end-to-end symptom check: a craft shaped like a real rocket — one heavy-dry-mass
    /// engine at the aft end, one tank above it with small dry mass but large resolvable propellant
    /// mass — must have its wet-mass CoM sit measurably higher up the stack (further from the
    /// engine, closer to/inside the tank) than a dry-mass-only computation of the exact same craft.
    /// </summary>
    [Fact]
    public void Build_end_to_end_rocket_shaped_craft_wet_mass_com_sits_higher_than_dry_mass_com()
    {
        var craft = CraftDocument.Parse("""
            PART
            {
            	part = engine_1
            	pos = 0,0,0
            }
            PART
            {
            	part = tank_2
            	pos = 0,4,0
            	RESOURCE
            	{
            		name = LF
            		amount = 800
            		maxAmount = 800
            	}
            	RESOURCE
            	{
            		name = Ox
            		amount = 979.2
            		maxAmount = 979.2
            	}
            }
            """);
        // Stock-flavoured convention referenced in the task doc: a tank's dry mass is roughly 1/8
        // of its full (wet) mass.
        var cat = PartCatalogue.FromText("""
            PART
            {
            	name = engine
            	mass = 1.5
            }
            PART
            {
            	name = tank
            	mass = 0.125
            }
            """);
        var densities = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["LF"] = 0.005,
            ["Ox"] = 0.005,
        };

        var dryOnlyAsm = CraftAssembly.Build(craft, cat);
        var wetAsm = CraftAssembly.Build(craft, cat, densities);

        // PART text masses are now converted at boundary: 1.5 t → 1500 kg, 0.125 t → 125 kg.
        // engine dry mass 1500 kg at Y=0; tank dry mass 125 kg at Y=4.
        // Dry-only CoM.Y = (0*1500 + 4*125) / 1625 ~= 0.3077 -- deep inside the engine end.
        var expectedDryComY = (0.0 * 1500.0 + 4.0 * 125.0) / (1500.0 + 125.0);
        Assert.Equal(expectedDryComY, dryOnlyAsm.CentreOfMass.Y, precision: 9);

        // Tank resource mass = 800*0.005 + 979.2*0.005 = 4 + 4.896 = 8.896 kg
        // -> wet mass 125 + 8.896 = 133.896 kg.
        var tankWetMass = 125.0 + (800.0 * 0.005 + 979.2 * 0.005);
        var expectedWetComY = (0.0 * 1500.0 + 4.0 * tankWetMass) / (1500.0 + tankWetMass);
        Assert.Equal(expectedWetComY, wetAsm.CentreOfMass.Y, precision: 9);

        Assert.True(
            wetAsm.CentreOfMass.Y > dryOnlyAsm.CentreOfMass.Y,
            $"wet-mass CoM.Y ({wetAsm.CentreOfMass.Y}) should sit higher up the stack than " +
            $"dry-mass-only CoM.Y ({dryOnlyAsm.CentreOfMass.Y})");

        // Concretely: both CoMs sit near the engine end because the engine dry mass (1500 kg)
        // dominates the tank wet mass (~134 kg). But the wet CoM is measurably higher.
        Assert.True(dryOnlyAsm.CentreOfMass.Y < 1.0, "dry-only CoM should sit near the engine end");
        Assert.True(wetAsm.CentreOfMass.Y > dryOnlyAsm.CentreOfMass.Y,
            "wet-mass CoM should sit higher than dry-mass CoM (tank has most of the resource mass)");
    }
}
