// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 758: crew transfer between the parts of one vessel (a docked vessel is one vessel), with free seats, full parts, no seats and blocked hatches.</summary>
public class CrewTransfer758Tests
{
    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Crew(params (string Part, string[] Names)[] seats) =>
        seats.ToDictionary(s => s.Part, s => (IReadOnlyList<string>)s.Names, StringComparer.Ordinal);

    private static readonly Func<string, int> Capacity = id => id switch { "pod" => 2, "cabin" => 1, "lab" => 3, _ => 0 };

    [Fact]
    public void A_person_moves_to_a_part_with_a_free_seat_and_takes_the_next_seat()
    {
        var crew = Crew(("pod", new[] { "Jeb", "Bill" }), ("lab", new[] { "Val" }));
        Assert.Null(CrewTransfer.Refusal(crew, Capacity, "Jeb", "lab"));
        var after = CrewTransfer.Move(crew, "Jeb", "lab");
        Assert.Equal(new[] { "Bill" }, after["pod"]);
        Assert.Equal(new[] { "Val", "Jeb" }, after["lab"]);
        // The input is not changed.
        Assert.Equal(new[] { "Jeb", "Bill" }, crew["pod"]);

        // The last person leaving a part drops it from the seat map.
        var solo = Crew(("cabin", new[] { "Bob" }));
        var soloAfter = CrewTransfer.Move(solo, "Bob", "lab");
        Assert.DoesNotContain("cabin", soloAfter.Keys);
        Assert.Equal(new[] { "Bob" }, soloAfter["lab"]);
    }

    [Fact]
    public void A_full_part_a_part_with_no_seats_the_same_part_and_a_stranger_are_refused()
    {
        var crew = Crew(("pod", new[] { "Jeb", "Bill" }), ("cabin", new[] { "Bob" }));
        Assert.Equal("This part is full.", CrewTransfer.Refusal(crew, Capacity, "Jeb", "cabin"));
        Assert.Equal("that part has no seats", CrewTransfer.Refusal(crew, Capacity, "Jeb", "tank"));
        Assert.Equal("already in that part", CrewTransfer.Refusal(crew, Capacity, "Jeb", "pod"));
        Assert.Equal("'Val' is not aboard", CrewTransfer.Refusal(crew, Capacity, "Val", "lab"));
        // A refused move leaves the map as it was.
        var same = CrewTransfer.Move(crew, "Jeb", "pod");
        Assert.Equal(new[] { "Jeb", "Bill" }, same["pod"]);
        Assert.Equal(3, CrewTransfer.FreeSeats(crew, Capacity, "lab"));
        Assert.Equal(0, CrewTransfer.FreeSeats(crew, Capacity, "cabin"));
    }

    [Fact]
    public void A_blocked_hatch_at_either_end_refuses_the_move_and_the_probe_is_blocked_only_by_another_parts_box()
    {
        var crew = Crew(("pod", new[] { "Jeb" }));
        Assert.Equal("Hatch is obstructed.", CrewTransfer.Refusal(crew, Capacity, "Jeb", "lab", id => id == "lab"));
        Assert.Equal("Hatch is obstructed.", CrewTransfer.Refusal(crew, Capacity, "Jeb", "lab", id => id == "pod"));
        Assert.Null(CrewTransfer.Refusal(crew, Capacity, "Jeb", "lab", _ => false));

        var box = new OrientedBox(new Vec3(1.0, 0, 0), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, new Vec3(0.5, 0.5, 0.5));
        var boxes = new[] { new PartBox("neighbour", box), new PartBox("pod", box with { Centre = Vec3.Zero }) };
        Assert.True(CrewTransfer.HatchBlocked(new Vec3(1.2, 0, 0), boxes, "pod"));
        Assert.False(CrewTransfer.HatchBlocked(new Vec3(2.0, 0, 0), boxes, "pod"));
        // Inside the part's own box is not "blocked by another part".
        Assert.False(CrewTransfer.HatchBlocked(new Vec3(0.1, 0, 0), boxes, "pod"));
    }

    // ---- across a dock (a real merge) ----------------------------------------------------------------------------------------------

    private const int BodyId = 2;
    private const double Mu = 1e14;

    private static CraftAssemblyPart Part(string id, string name, double y, string? parent, Quat? rot = null) =>
        new(id, name, new Pose(new Vec3(0, y, 0), rot ?? Quat.Identity), 1.0, ParentInstanceId: parent);

    private static RailsVessel Rails(string name, Vec3 pos)
    {
        var vel = new Vec3(0, System.Math.Sqrt(Mu / 700_000.0), 0);
        var el = TwoBody.ElementsFromState(Mu, new StateVector(pos, vel), 0, BodyId);
        return new RailsVessel(BodyId, el, 0, name);
    }

    /// <summary>Two stacks (pod, port) docked nose to nose; each pod has a person.</summary>
    private static SimWorld Docked()
    {
        var w = new SimWorld(new[] { new BodyRecord(BodyId, 1e14, 1e12, null, 600_000) }, new Dictionary<int, Vec3> { [BodyId] = Vec3.Zero });
        var a = new[] { Part("a.pod", "t.pod", 0, null), Part("a.port", "t.dockingPort", 1, "a.pod") };
        var b = new[] { Part("b.pod", "t.pod", 0, null), Part("b.port", "t.dockingPort", 1, "b.pod") };
        var pos = new Vec3(700_000, 0, 0);
        w.AddVessel(Rails("Alpha", pos), partNames: a.Select(p => p.PartName).ToList(), assemblyParts: a, attitude: Quat.Identity);
        w.AddVessel(Rails("Beta", pos + new Vec3(0, 0, 2)), partNames: b.Select(p => p.PartName).ToList(), assemblyParts: b, attitude: Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI));
        w.SetCrew(0, Crew(("a.pod", new[] { "Jeb" })));
        w.SetCrew(1, Crew(("b.pod", new[] { "Bill" })));
        var result = w.TryDock(0, 1, maxDistance: 20, maxRelSpeed: 100);
        Assert.True(result.Success, result.Reason);
        return w;
    }

    [Fact]
    public void After_a_dock_the_two_crews_are_one_seat_map_and_a_person_moves_across_the_dock()
    {
        var w = Docked();
        Assert.Single(w.Vessels);
        var crew = w.Vessels[0].Crew!;
        Assert.Equal(2, crew.Count);
        Assert.Equal("b.pod", CrewTransfer.PartOf(crew, "Bill"));
        // Both pods have one seat: the destination is full until its occupant has left; with a bigger pod the move is allowed.
        Assert.Equal("This part is full.", CrewTransfer.Refusal(crew, id => 1, "Jeb", "b.pod"));
        Assert.Null(CrewTransfer.Refusal(crew, id => id == "b.pod" ? 2 : 1, "Jeb", "b.pod"));
        var after = CrewTransfer.Move(crew, "Jeb", "b.pod");
        w.SetCrew(0, after);
        Assert.Equal(new[] { "Bill", "Jeb" }, w.Vessels[0].Crew!["b.pod"]);
        Assert.DoesNotContain("a.pod", w.Vessels[0].Crew!.Keys);
    }
}
