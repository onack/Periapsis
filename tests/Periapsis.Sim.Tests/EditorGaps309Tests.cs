// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 309: the editor's shared centres (mass and thrust) and the autosave file rule both heads use.</summary>
public class EditorGaps309Tests
{
    private static AttachmentNode Node(string key)
    {
        Assert.True(AttachmentNode.TryParse(key, "0,0,0,0,-1,0", out var n));
        return n;
    }

    private static PartCatalogue Catalogue() => new(new[]
    {
        PartDefinition.Parse("PART\n{\n    name = pod\n    mass = 1\n}"),
        PartDefinition.Parse("PART\n{\n    name = big\n    mass = 1\n    MODULE\n    {\n        name = ModuleEngines\n        maxThrust = 200\n    }\n}"),
        PartDefinition.Parse("PART\n{\n    name = small\n    mass = 1\n    MODULE\n    {\n        name = ModuleEngines\n        maxThrust = 100\n    }\n}"),
        PartDefinition.Parse("PART\n{\n    name = tank\n    mass = 2\n}"),
    });

    private static EditorAssemblyDraft ThreePart(EditorFacility facility = EditorFacility.VAB)
    {
        var draft = new EditorAssemblyDraft(facility);
        var root = draft.PlaceRoot("pod", 1.0);
        var big = draft.AttachAt(root, Node("node_stack_bottom"), "big", Node("node_stack_top"), new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0);
        draft.AttachAt(big, Node("node_stack_bottom"), "small", Node("node_stack_top"), new Pose(new Vec3(0, -5, 0), Quat.Identity), 1.0);
        return draft;
    }

    [Fact]
    public void Thrust_centre_is_the_thrust_weighted_engine_origin()
    {
        // 200 kN at y = -2 and 100 kN at y = -5: (-2*200 + -5*100) / 300 = -3. The pod (no engine) does not count; the mass centre is the plain mean (-7/3).
        var centres = EditorCentres.Compute(ThreePart(), Catalogue());
        Assert.NotNull(centres.CentreOfThrust);
        Assert.Equal(-3.0, centres.CentreOfThrust!.Value.Y, 9);
        Assert.Equal(0.0, centres.CentreOfThrust.Value.X, 9);
        Assert.Equal(-7.0 / 3.0, centres.CentreOfMass.Y, 9);

        // A draft without an engine has no thrust centre, and its centre of mass is the pod's.
        var podOnly = new EditorAssemblyDraft();
        podOnly.PlaceRoot("pod", 1.0);
        var podCentres = EditorCentres.Compute(podOnly, Catalogue());
        Assert.Null(podCentres.CentreOfThrust);
        Assert.Equal(0.0, podCentres.CentreOfMass.Y, 9);
    }

    [Fact]
    public void Plan573_thrust_direction_is_the_engines_part_axis_and_a_loose_part_moves_no_centre()
    {
        var draft = ThreePart();
        var before = EditorCentres.Compute(draft, Catalogue());
        Assert.NotNull(before.ThrustDirection);
        Assert.Equal(1.0, before.ThrustDirection!.Value.Y, 9); // identity rotations: part +Y

        // A free-placed heavy engine far off to the side: loose, so neither centre changes.
        draft.PlaceFree("big", new Pose(new Vec3(40, -9, 0), Quat.Identity), 50.0);
        var after = EditorCentres.Compute(draft, Catalogue());
        Assert.Equal(before.CentreOfMass.X, after.CentreOfMass.X, 9);
        Assert.Equal(before.CentreOfMass.Y, after.CentreOfMass.Y, 9);
        Assert.Equal(before.CentreOfThrust!.Value.X, after.CentreOfThrust!.Value.X, 9);
        Assert.Equal(before.CentreOfThrust.Value.Y, after.CentreOfThrust.Value.Y, 9);
    }

    [Fact]
    public void Plan594_thrust_line_offset_is_zero_on_axis_and_the_perpendicular_distance_off_it()
    {
        // The on-axis stack: CoM and CoT both on x = 0, thrust along +Y.
        var symmetric = EditorCentres.ThrustLineOffset(EditorCentres.Compute(ThreePart(), Catalogue()));
        Assert.NotNull(symmetric);
        Assert.True(symmetric!.Value < 1e-9);

        // A mass 0.5 m to the side and 3 m along the line: the distance is the 0.5 m across it, whatever the along-line gap.
        var side = new EditorCentres.Centres(new Vec3(0.5, -3, 0), new Vec3(0, 0, 0), Vec3.UnitY);
        Assert.Equal(0.5, EditorCentres.ThrustLineOffset(side)!.Value, 9);
        // A tilted line (45 degrees in x-y) through the origin: the point (1, 0, 0) is sqrt(0.5) from it.
        var tilted = new EditorCentres.Centres(new Vec3(1, 0, 0), new Vec3(0, 0, 0), new Vec3(1, 1, 0).Normalized);
        Assert.Equal(System.Math.Sqrt(0.5), EditorCentres.ThrustLineOffset(tilted)!.Value, 9);

        // No engine: no number.
        Assert.Null(EditorCentres.ThrustLineOffset(new EditorCentres.Centres(Vec3.Zero, null)));
    }

    [Fact]
    public void Autosave_name_place_restored_name_and_round_trip_with_the_launch_copy()
    {
        Assert.Equal("autosave-VAB.craft", EditorCraftFiles.AutosaveFileName(EditorFacility.VAB));
        Assert.Equal("autosave-SPH.craft", EditorCraftFiles.AutosaveFileName(EditorFacility.SPH));
        Assert.Equal(Path.Combine("x", "Editor", "autosave-SPH.craft"), EditorCraftFiles.AutosavePath(Path.Combine("x", "Editor"), EditorFacility.SPH));

        var dir = Path.Combine(TestTemp.Root, "periapsis-309-" + Guid.NewGuid().ToString("N"));
        try
        {
            var catalogue = Catalogue();
            Assert.Null(EditorCraftFiles.LoadAutosave(dir, EditorFacility.VAB, catalogue, out _, out var none));
            Assert.Equal("", none);

            // Plan 804: a placeholder autosave takes the name of the last launch.
            var fallback = EditorCraftFiles.WriteAutosave(ThreePart(), catalogue, dir, null);
            var fallbackText = File.ReadAllText(fallback);
            Assert.Equal("Duna Lander", EditorCraftFiles.RestoredShipName(fallbackText, " Duna Lander "));
            Assert.Equal("", EditorCraftFiles.RestoredShipName(fallbackText, null));
            Assert.Equal("", EditorCraftFiles.RestoredShipName(fallbackText, EditorCraftFiles.LaunchShipName));
            Assert.Equal("", EditorCraftFiles.RestoredShipName(fallbackText, EditorCraftFiles.UntitledShipName));
            var named = File.ReadAllText(EditorCraftFiles.WriteAutosave(ThreePart(), catalogue, dir, "Own Name"));
            Assert.Equal("Own Name", EditorCraftFiles.RestoredShipName(named, "Other"));

            // The craft name and description are kept; an unnamed craft restores with no name.
            var draft = ThreePart();
            var path = EditorCraftFiles.WriteAutosave(draft, catalogue, dir, "  My Rocket ", "A test craft");
            var text = File.ReadAllText(path);
            Assert.Equal("My Rocket", EditorCraftFiles.RestoredShipName(text));
            Assert.Contains("A test craft", text);
            EditorCraftFiles.WriteAutosave(draft, catalogue, dir, null);
            Assert.Equal("", EditorCraftFiles.RestoredShipName(File.ReadAllText(path)));
            EditorCraftFiles.WriteAutosave(draft, catalogue, dir, EditorCraftFiles.UntitledShipName);
            Assert.Equal("", EditorCraftFiles.RestoredShipName(File.ReadAllText(path)));

            // Writes and loads back an equal draft, and the launch copies to it.
            path = EditorCraftFiles.WriteAutosave(draft, catalogue, dir);
            Assert.Equal(EditorCraftFiles.AutosavePath(dir, EditorFacility.VAB), path);
            var loaded = EditorCraftFiles.LoadAutosave(dir, EditorFacility.VAB, catalogue, out _, out var error);
            Assert.True(loaded is not null, error);
            Assert.Equal(3, loaded!.Entries.Count);
            var before = EditorCentres.Compute(draft, catalogue);
            var after = EditorCentres.Compute(loaded, catalogue);
            Assert.True((before.CentreOfMass - after.CentreOfMass).Magnitude < 1e-6);

            var launch = EditorCraftFiles.WriteLaunch(draft, catalogue, dir);
            File.Delete(path);
            EditorCraftFiles.CopyLaunchToAutosave(launch, dir, EditorFacility.VAB);
            Assert.Equal(File.ReadAllText(launch), File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
    }
}
