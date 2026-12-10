// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>Plan 276: the shared interior layout rules on a small hand-built room (a floor, a foundation under it, a roof, a backdrop and lights), with every value worked out by hand.</summary>
public class EditorInteriorLayoutTests
{
    private static readonly float[] Origin = { 0, 0, 0 };
    private static readonly float[] NoTurn = { 0, 0, 0, 1 };
    private static readonly float[] One = { 1, 1, 1 };

    // A quad at height y over x0..x1, z0..z1; up-facing in the engine's winding (clockwise seen from above), or the reverse for a ceiling.
    private static MeshData Quad(float y, float x0, float x1, float z0, float z1, bool up)
    {
        var positions = new[] { x0, y, z0, x0, y, z1, x1, y, z1, x1, y, z0 };
        var indices = up ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 };
        return new MeshData(positions, new[] { new SubmeshData(indices) });
    }

    private static ObjectNode Mesh(string name, MeshData mesh) =>
        new(name, Origin, NoTurn, One, new[] { mesh }, Array.Empty<ObjectNode>());

    private static ObjectNode LightAt(string name, float x, float y, float z) =>
        new(name, new[] { x, y, z }, NoTurn, One, Array.Empty<MeshData>(), Array.Empty<ObjectNode>(),
            light: new LightData { Type = 2, Enabled = true, Intensity = 1f, Range = 30f });

    private static FacilityModelResult Room(bool withVolume = true)
    {
        // Interior frame: the floor at height 2 and the foundation at 1.2 over x -10..14, z -10..10; a roof facing down at 30; a backdrop "groundPlane" facing up at 5.
        // The room is x -10..14 (middle 2), y 1.2..30, z -10..10 (middle 0), so the shift is (-2, -2, 0) and the room is 24 x 28.8 x 20.
        // Lights (world positions after the shift, build centre (0, 8, 0)): A above, B, C, D, F around at 10 m, E far off; interior = world + (2, 2, 0).
        var children = new List<ObjectNode>
        {
            Mesh("floor", Quad(2f, -10, 14, -10, 10, up: true)),
            Mesh("foundation", Quad(1.2f, -10, 14, -10, 10, up: true)),
            Mesh("roof", Quad(30f, -10, 14, -10, 10, up: false)),
            Mesh("groundPlane", Quad(5f, -10, 14, -10, 10, up: true)),
            Mesh("floorDecal", Quad(2.1f, -10, 14, -10, 10, up: true)),
            LightAt("A", 2, 20, 0),
            LightAt("B", 12, 10, 0),
            LightAt("C", -8, 10, 0),
            LightAt("D", 2, 10, 10),
            LightAt("F", 2, 10, -10),
            LightAt("E", 2, 102, 0),
        };
        var root = new ObjectNode("VABlvl2", Origin, NoTurn, One, Array.Empty<MeshData>(), children);
        return new FacilityModelResult
        {
            RootNode = root,
            BuildVolume = withVolume ? new BuildVolume { CentreX = 2, CentreY = 8, ExtentY = 8, ExtentX = 10, ExtentZ = 10 } : null,
        };
    }

    private static void Near(double expected, double actual, double eps = 1e-6) =>
        Assert.True(Math.Abs(expected - actual) < eps, $"expected {expected}, got {actual}");

    [Fact]
    public void The_room_floor_is_the_highest_upward_face_and_the_room_leaves_out_the_backdrop_and_is_centred_on_the_origin()
    {
        // The floor is the highest upward face under the origin, not the foundation, the roof, the backdrop or a decal.
        var plan = EditorInteriorLayout.Plan(Room(), EditorFacility.VAB);
        Assert.True(plan.HasRoom);
        Assert.True(plan.FloorFromSurface);
        Near(2.0, plan.FloorHeight);
        Near(-2.0, plan.OffsetY);

        Near(8.0, plan.AnchorY); // the assembly origin stands at the build volume's centre height
        Near(0.0, EditorInteriorLayout.Plan(Room(withVolume: false), EditorFacility.VAB).AnchorY);

        Near(-10, plan.RoomMin.X);
        Near(1.2, plan.RoomMin.Y);
        Near(14, plan.RoomMax.X);
        Near(30, plan.RoomMax.Y);
        Near(24, plan.RoomSize.X);
        Near(28.8, plan.RoomSize.Y);
        Near(20, plan.RoomSize.Z);
        Near(-2.0, plan.OffsetX);
        Near(0.0, plan.OffsetZ);
    }

    [Fact]
    public void The_room_is_centred_on_the_build_volume_not_on_the_bounds_when_there_is_one_plan_556()
    {
        // A volume under the interior frame's origin keeps the origin as the room's middle even when outbuildings stretch the bounds to one side.
        var room = Room();
        var plan = EditorInteriorLayout.Plan(new FacilityModelResult { RootNode = room.RootNode, BuildVolume = new BuildVolume { CentreX = 0, CentreY = 8, CentreZ = 0, ExtentX = 10, ExtentY = 8, ExtentZ = 10 } }, EditorFacility.VAB);
        Near(0.0, plan.OffsetX);
        Near(0.0, plan.OffsetZ);
    }

    [Fact]
    public void The_backdrop_names_are_ground_and_shadow_plane_in_any_case()
    {
        Assert.True(EditorInteriorLayout.IsBackdrop("SPH_lev1_ground"));
        Assert.True(EditorInteriorLayout.IsBackdrop("groundPlane"));
        Assert.True(EditorInteriorLayout.IsBackdrop("ShadowPlane"));
        Assert.False(EditorInteriorLayout.IsBackdrop("VAB_floor"));
        Assert.False(EditorInteriorLayout.IsBackdrop(""));
    }

    [Fact]
    public void Four_lights_around_the_build_centre_are_kept_and_the_dearth_of_the_fifth_brightens_them_by_a_quarter()
    {
        // Five lights reach the centre 10 m off with range 30: each strength is 1 x (1 - 10/30)^2 = 4/9. The far one (E) does not reach. Four are kept, so they carry 5/4 of the light.
        var plan = EditorInteriorLayout.Plan(Room(), EditorFacility.VAB);
        Assert.Equal(6, plan.LightCount);
        Assert.Equal(new[] { "A", "B", "C", "D" }, plan.KeptLights.Select(l => l.Node.Name).ToArray());
        Assert.True(plan.KeptLights[0].PerPixel);
        Assert.All(plan.KeptLights.Skip(1), l => Assert.False(l.PerPixel));
        Near(1.25, plan.IntensityScale);
        // The first one's place in the room frame: interior (2, 20, 0) plus the shift (-2, -2, 0).
        Near(0, plan.KeptLights[0].WorldX);
        Near(18, plan.KeptLights[0].WorldY);
    }

    [Fact]
    public void The_camera_is_framed_from_the_rooms_short_side()
    {
        var vab = EditorInteriorLayout.Plan(Room(), EditorFacility.VAB).Camera!;
        Near(15, vab.PitchDegrees);
        Near(9.0, vab.Distance);        // 0.45 x the 20 m short side
        Near(8.0, vab.OrbitCentreY);    // the build volume's centre height
        Near(25.92, vab.MaxOrbitY);     // 0.9 x the 28.8 m height
        Near(0.0, vab.MinOrbitY);
        var sph = EditorInteriorLayout.Plan(Room(), EditorFacility.SPH).Camera!;
        Near(8, sph.PitchDegrees);
        Near(1, sph.MinDistance);
        Near(400, sph.MaxDistance);
    }

    [Fact]
    public void Without_a_volume_the_orbit_centre_is_a_quarter_of_the_height()
    {
        var frame = EditorInteriorLayout.FrameCamera(EditorFacility.VAB, (24, 28.8, 20), 0);
        Near(7.2, frame.OrbitCentreY);
    }

    [Fact]
    public void An_empty_extraction_has_no_room()
    {
        Assert.False(EditorInteriorLayout.Plan(new FacilityModelResult(), EditorFacility.VAB).HasRoom);
    }
}
