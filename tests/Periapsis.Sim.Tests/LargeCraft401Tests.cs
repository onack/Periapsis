// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Diagnostics;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 401: the second round of large-craft work keeps what the plain computation gave. The per-list caches (render parts, the body-frame conversion, the thermal links) answer what a
/// fresh computation answers; a live-mass refresh does not make a mass-independent cache start over; a staging's split hands every per-part record to the piece that holds the part
/// (the partitions were a search of every piece for every record); the profiler logs the frames that took too long.
/// </summary>
[Collection("FrameProfilerStatics")]
public class LargeCraft401Tests
{
    private static CraftAssemblyPart Part(string id, string? parent, double y, double mass = 100.0, string name = "tank") =>
        new(id, name, new Pose(new Vec3(0, y, 0), Quat.Identity), mass, ParentInstanceId: parent);

    // --- the profiler's hitch log --------------------------------------------------------------

    [Fact]
    public void FrameProfiler_logs_a_slow_frame_with_its_largest_scopes_after_the_warm_up()
    {
        // Load-robust (plan 2209): the test does not depend on how long an ordinary frame takes. The threshold is out of reach (1e9 ms) for every frame
        // except the one the test makes slow: Thread.Sleep(80) is at least 80 ms of wall time, and the threshold is 30 ms. Before, the warm-up loop and the
        // quick frame after the slow one ran at the 30 ms threshold, and a 36 ms stall of a loaded machine logged a second hitch.
        const double unreachable = 1e9;
        FrameProfiler.Enable();
        var before = FrameProfiler.HitchMs;
        FrameProfiler.HitchMs = unreachable;
        try
        {
            for (var i = 0; i < FrameProfiler.WarmupFrames + 5; i++)
                FrameProfiler.EndFrame();
            Assert.Empty(FrameProfiler.Hitches);

            FrameProfiler.HitchMs = 30;
            Thread.Sleep(80);
            FrameProfiler.Add("heavy-scope", 70.0);
            FrameProfiler.Add("light-scope", 1.0);
            FrameProfiler.EndFrame();

            var logged = Assert.Single(FrameProfiler.Hitches);
            Assert.Contains("heavy-scope", logged, StringComparison.Ordinal);
            Assert.True(logged.IndexOf("heavy-scope", StringComparison.Ordinal) < logged.IndexOf("light-scope", StringComparison.Ordinal), "largest first");

            // A frame of unknown length, under a threshold it cannot reach, is not logged.
            FrameProfiler.HitchMs = unreachable;
            FrameProfiler.EndFrame();
            Assert.Single(FrameProfiler.Hitches);
        }
        finally
        {
            FrameProfiler.HitchMs = before;
            FrameProfiler.Disable();
        }
        Assert.Empty(FrameProfiler.Hitches);
    }

    // --- the part list lineage -----------------------------------------------------------------

    [Fact]
    public void A_list_made_by_a_mass_refresh_shares_its_source_root_and_a_new_list_is_its_own()
    {
        var first = new List<CraftAssemblyPart> { Part("a", null, 0), Part("b", "a", 2) };
        var second = new List<CraftAssemblyPart>(first);
        var third = new List<CraftAssemblyPart>(first);

        Assert.Same(first, PartListLineage.RootOf(first));
        PartListLineage.DerivedByMass(second, first);
        PartListLineage.DerivedByMass(third, second);

        Assert.Same(first, PartListLineage.RootOf(second));
        Assert.Same(first, PartListLineage.RootOf(third));

        var unrelated = new List<CraftAssemblyPart>(first);
        Assert.Same(unrelated, PartListLineage.RootOf(unrelated));
        Assert.NotSame(first, PartListLineage.RootOf(unrelated));
    }

    [Fact]
    public void LiveMassRefresh_results_are_derived_from_the_list_they_refreshed()
    {
        const string partsText = """
            PART
            {
                name = eng
                mass = 1.5
            }
            PART
            {
                name = tnk
                mass = 0.1
                RESOURCE
                {
                    name = LiquidFuel
                    amount = 1000
                    maxAmount = 1000
                }
            }
            """;
        const string craftText = """
            PART
            {
                part = eng_1
                pos = 0,-4,0
                rot = 0,0,0,1
                link = tnk_2
            }
            PART
            {
                part = tnk_2
                pos = 0,0,0
                rot = 0,0,0,1
                link = eng_1
            }
            """;
        var densities = new Dictionary<string, double>(StringComparer.Ordinal) { ["LiquidFuel"] = 1.0 };
        var craft = CraftDocument.Parse(craftText);
        var catalogue = PartCatalogue.FromText(partsText);
        var asm = CraftAssembly.Build(craft, catalogue, densities);
        var inventory = CraftResourceBuilder.BuildInventory(craft, catalogue, densities).Inventory;
        var dry = new Dictionary<string, double>(StringComparer.Ordinal) { ["eng"] = 1500.0, ["tnk"] = 100.0 };

        var tanks = new List<ResourceTank>(inventory.Tanks);
        for (var i = 0; i < tanks.Count; i++)
            tanks[i] = tanks[i].WithAmount(tanks[i].Amount * 0.5);
        var burned = inventory.WithTanks(tanks);

        var scratch = new Dictionary<string, double>();
        var fresh = LiveMassRefresh.Refresh(asm.Parts, burned, dry, scratch, force: true);
        Assert.NotNull(fresh);
        Assert.NotSame(asm.Parts, fresh);
        Assert.Same(PartListLineage.RootOf(asm.Parts), PartListLineage.RootOf(fresh!));

        // A second refresh of the refreshed list is still in the same family: one cache entry serves the whole burn.
        for (var i = 0; i < tanks.Count; i++)
            tanks[i] = tanks[i].WithAmount(tanks[i].Amount * 0.5);
        var again = LiveMassRefresh.Refresh(fresh!, inventory.WithTanks(tanks), dry, scratch, force: true);
        Assert.NotNull(again);
        Assert.Same(PartListLineage.RootOf(asm.Parts), PartListLineage.RootOf(again!));
    }

    // --- the body-frame conversion cache -------------------------------------------------------

    [Fact]
    public void BodyFrame_conversion_is_kept_for_the_same_list_and_centre_and_redone_for_another_centre()
    {
        IReadOnlyList<CraftAssemblyPart> parts = new List<CraftAssemblyPart> { Part("a", null, 0), Part("b", "a", 2, 50), Part("c", "b", 5, 10) };
        var com = new Vec3(0, 1.5, 0);

        var first = DemoFreePlaySession.ToBodyFrameAboutCom(parts, com);
        var second = DemoFreePlaySession.ToBodyFrameAboutCom(parts, com);
        Assert.Same(first, second);
        Assert.Equal(parts.Count, first.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            var expected = CraftAssembly.AssemblyToBodyPose(new Pose(parts[i].LocalPose.Position - com, parts[i].LocalPose.Rotation));
            Assert.True((first[i].LocalPose.Position - expected.Position).Magnitude < 1e-12, $"part {i} position");
            Assert.Equal(parts[i].PartInstanceId, first[i].PartInstanceId);
            Assert.Equal(parts[i].MassKg, first[i].MassKg);
        }

        var moved = DemoFreePlaySession.ToBodyFrameAboutCom(parts, new Vec3(0, 2.5, 0));
        Assert.NotSame(first, moved);
        Assert.True((moved[0].LocalPose.Position - first[0].LocalPose.Position).Magnitude > 0.5, "another centre of mass moves the poses");
        // And back: the entry follows the last request, so the first answer is rebuilt, not stale.
        var back = DemoFreePlaySession.ToBodyFrameAboutCom(parts, com);
        for (var i = 0; i < parts.Count; i++)
            Assert.True((back[i].LocalPose.Position - first[i].LocalPose.Position).Magnitude < 1e-12);
    }

    // --- the render parts cache ----------------------------------------------------------------

    [Fact]
    public void Render_parts_follow_the_list_and_its_centre_of_mass_through_the_cache()
    {
        var parts = new List<CraftAssemblyPart> { Part("a", null, 0, 1000), Part("b", "a", 3, 100), Part("c", "b", 6, 100) };

        var first = SimPresentationAdapter.BuildVesselSnapshot(0, "v", assemblyParts: parts).Parts!;
        var again = SimPresentationAdapter.BuildVesselSnapshot(0, "v", assemblyParts: parts).Parts!;
        Assert.Equal(first.Count, again.Count);
        for (var i = 0; i < first.Count; i++)
            Assert.True((first[i].VesselBodyLocalPosition - again[i].VesselBodyLocalPosition).Magnitude < 1e-12);

        // The same parts with other masses (a burn) are a different list with another centre of mass: every rebased position moves with it.
        var lighter = new List<CraftAssemblyPart> { parts[0], parts[1] with { MassKg = 5000 }, parts[2] };
        var moved = SimPresentationAdapter.BuildVesselSnapshot(0, "v", assemblyParts: lighter).Parts!;
        double Com(IReadOnlyList<CraftAssemblyPart> list)
        {
            double m = 0, w = 0;
            foreach (var p in list)
            {
                m += p.MassKg ?? 0;
                w += (p.MassKg ?? 0) * p.LocalPose.Position.Y;
            }
            return w / m;
        }
        var shiftAssembly = Com(lighter) - Com(parts);
        Assert.True(System.Math.Abs(shiftAssembly) > 0.1);
        for (var i = 0; i < first.Count; i++)
        {
            var delta = CraftAssembly.AssemblyToBodyPosition(new Vec3(0, shiftAssembly, 0));
            var observed = first[i].VesselBodyLocalPosition - moved[i].VesselBodyLocalPosition;
            Assert.True((observed - delta).Magnitude < 1e-9, $"part {i} moved by {observed} not {delta}");
        }

        // The first list still answers as it did (its entry was not overwritten by the second list's).
        var third = SimPresentationAdapter.BuildVesselSnapshot(0, "v", assemblyParts: parts).Parts!;
        for (var i = 0; i < first.Count; i++)
            Assert.True((first[i].VesselBodyLocalPosition - third[i].VesselBodyLocalPosition).Magnitude < 1e-12);
    }

    // --- the split's partitions ----------------------------------------------------------------

    [Fact]
    public void A_split_into_many_pieces_hands_every_per_part_record_to_the_piece_holding_the_part()
    {
        const double mu = 1e14;
        const double radius = 6e6;
        var body = new BodyRecord(1, mu, 1e12, null, radius);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [1] = Vec3.Zero }, 0);

        // A core with twelve radial decouplers, each carrying a booster; a chute, a temperature and an activation on every booster, and a crew seat on one.
        const int arms = 12;
        var parts = new List<CraftAssemblyPart> { Part("core", null, 0, 2000) };
        var cuts = new List<string>();
        for (var k = 0; k < arms; k++)
        {
            parts.Add(Part($"dec{k}", "core", 1 + k * 0.1, 10, "decoupler"));
            parts.Add(Part($"boost{k}", $"dec{k}", 1 + k * 0.1, 300, "booster"));
            cuts.Add($"dec{k}");
        }

        var densities = new ResourceDefinition("LF", 1.0);
        var inventory = new ResourceInventory(100, new[] { new ResourceTank(densities, 40, 40) });
        var elements = new OrbitalElements(radius + 200_000, 0, 0, 0, 0, 0, 0, 1);
        world.AddVessel(new RailsVessel(1, elements, 0, "Rocket"), inventory, parts.ConvertAll(p => p.PartName), assemblyParts: parts);

        var activated = new HashSet<string>(StringComparer.Ordinal) { "core" };
        var chutes = new Dictionary<string, ParachuteState>(StringComparer.Ordinal);
        var temperatures = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var k = 0; k < arms; k++)
        {
            if (k % 2 == 0)
                activated.Add($"boost{k}");
            chutes[$"boost{k}"] = new ParachuteState(ParachutePhase.Armed);
            temperatures[$"boost{k}"] = 300 + k;
            temperatures[$"dec{k}"] = 400 + k;
        }
        temperatures["core"] = 250;
        world.SetActivatedPartIds(0, activated);
        world.SetParachuteStates(0, chutes);
        world.SetPartTemperatures(0, temperatures);
        world.SetCrew(0, new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["core"] = new[] { "Pilot" },
            ["boost3"] = new[] { "Passenger" },
        });

        var pieces = world.DecouplerSplit(0, cuts, separationDistance: 5);
        Assert.Equal(arms, pieces);
        Assert.Equal(arms + 1, world.Vessels.Count);

        var seenActivated = new HashSet<string>(StringComparer.Ordinal);
        var seenChutes = new HashSet<string>(StringComparer.Ordinal);
        var seenTemperatures = new Dictionary<string, double>(StringComparer.Ordinal);
        var seenCrew = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vessel in world.Vessels)
        {
            var held = new HashSet<string>(vessel.AssemblyParts!.Select(p => p.PartInstanceId), StringComparer.Ordinal);
            foreach (var id in vessel.ActivatedPartIds ?? new HashSet<string>())
            {
                Assert.Contains(id, held);
                Assert.True(seenActivated.Add(id), $"{id} activated in two pieces");
            }
            foreach (var id in vessel.ParachuteStates?.Keys ?? Enumerable.Empty<string>())
            {
                Assert.Contains(id, held);
                Assert.True(seenChutes.Add(id));
            }
            foreach (var (id, kelvin) in vessel.PartTemperatures ?? new Dictionary<string, double>())
            {
                Assert.Contains(id, held);
                seenTemperatures.Add(id, kelvin);
            }
            foreach (var id in vessel.Crew?.Keys ?? Enumerable.Empty<string>())
            {
                Assert.Contains(id, held);
                Assert.True(seenCrew.Add(id));
            }
        }

        // Nothing was lost or invented: the union of the pieces' records is the vessel's records, with their values.
        Assert.True(activated.SetEquals(seenActivated));
        Assert.True(new HashSet<string>(chutes.Keys, StringComparer.Ordinal).SetEquals(seenChutes));
        Assert.Equal(temperatures.Count, seenTemperatures.Count);
        foreach (var (id, kelvin) in temperatures)
            Assert.Equal(kelvin, seenTemperatures[id], 9);
        Assert.True(new HashSet<string>(StringComparer.Ordinal) { "core", "boost3" }.SetEquals(seenCrew));

        // The piece that holds boost3 is the one that holds the passenger, with its own chute and temperature.
        var holder = world.Vessels.Single(v => v.AssemblyParts!.Any(p => p.PartInstanceId == "boost3"));
        Assert.Equal(new[] { "Passenger" }, holder.Crew!["boost3"]);
        Assert.Contains("boost3", holder.ParachuteStates!.Keys);
        Assert.Equal(303, holder.PartTemperatures!["boost3"], 9);
        Assert.Equal(403, holder.PartTemperatures!["dec3"], 9);
        Assert.DoesNotContain("boost3", holder.ActivatedPartIds ?? new HashSet<string>());
    }
}
