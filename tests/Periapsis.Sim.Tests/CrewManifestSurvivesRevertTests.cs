// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>The crew manifest of the editor: the Empty and Default choices travel with the launch and the revert record, "Default fill" always seats someone, and a craft nobody can control is refused.</summary>
public sealed class CrewManifestSurvivesRevertTests
{
    private static CrewRoster Roster() => new(new[]
    {
        new CrewMember("Ada", CrewRole.Pilot, CrewStatus.Available),
        new CrewMember("Bo", CrewRole.Engineer, CrewStatus.Available),
        new CrewMember("Cy", CrewRole.Scientist, CrewStatus.Available),
    });

    private static EditorAssemblyDraft Draft(out string root)
    {
        var draft = new EditorAssemblyDraft();
        root = draft.PlaceRoot("pod");
        return draft;
    }

    private static int Capacity(string name) => name == "pod" ? 2 : 0;

    private static CrewRoster RosterWithEngineerOnThePad() => new(new[]
    {
        new CrewMember("Ada", CrewRole.Pilot, CrewStatus.Available),
        new CrewMember("Bo", CrewRole.Engineer, CrewStatus.Assigned), // still aboard the craft left on the pad when the game was quit
    });

    [Fact]
    public void A_restored_seat_of_an_unavailable_person_shows_default_and_a_named_available_person_comes_back()
    {
        {
            var draft = Draft(out _);
            var crew = new EditorCrewAssignment(RosterWithEngineerOnThePad());
            crew.Restore(new Dictionary<int, IReadOnlyList<string>> { [0] = new[] { "Bo", EditorCrewAssignment.Empty } }, draft, Capacity);
            Assert.Equal(new[] { EditorCrewAssignment.Auto, EditorCrewAssignment.Empty }, crew.SeatsOf(0, 2)); // not shown as Bo
            Assert.Null(crew.LaunchRefusal(draft, Capacity, _ => false)); // the default pick seats the pilot
            Assert.Equal(1, crew.OccupiedByEntryId(draft, Capacity).Values.Sum());
        }
        {
            var draft = Draft(out _);
            var only = new CrewRoster(new[] { new CrewMember("Bo", CrewRole.Engineer, CrewStatus.Assigned) });
            var crew = new EditorCrewAssignment(only);
            crew.Restore(new Dictionary<int, IReadOnlyList<string>> { [0] = new[] { "Bo", EditorCrewAssignment.Empty } }, draft, Capacity);
            Assert.Equal(EditorCrewAssignment.Auto, crew.SeatsOf(0, 2)[0]);
            Assert.NotNull(crew.LaunchRefusal(draft, Capacity, _ => false));
        }
        {
            // Restore puts a named person back and drops one who can no longer be chosen.
            var draft = Draft(out _);
            var manifest = new Dictionary<int, IReadOnlyList<string>> { [0] = new[] { "Bo", "Gone" } };
            var crew = new EditorCrewAssignment(Roster());
            crew.Restore(manifest, draft, Capacity);
            Assert.Equal(new[] { "Bo", EditorCrewAssignment.Auto }, crew.SeatsOf(0, 2));
        }
    }

    [Fact]
    public void One_seat_empty_and_one_default_launches_with_one_person_in_the_default_seat()
    {
        var draft = Draft(out _);
        var crew = new EditorCrewAssignment(Roster());
        Assert.True(crew.Set(0, 0, 2, EditorCrewAssignment.Empty));
        var manifest = crew.LaunchManifest(draft, Capacity)!;
        Assert.Equal(new[] { EditorCrewAssignment.Empty, EditorCrewAssignment.Auto }, manifest[0]);
        var seated = CrewAssignment.ApplyManifest(new[] { new SeatPart("pod", 2, true) }, Roster(), new Dictionary<string, IReadOnlyList<string>> { ["pod"] = manifest[0] });
        Assert.Equal(new[] { "Ada" }, seated["pod"]); // the default pick (the pilot), whatever the other seat holds
    }

    [Fact]
    public void Both_seats_empty_launch_with_nobody_both_default_with_two_and_a_default_seat_does_not_take_a_named_person()
    {
        var parts = new[] { new SeatPart("pod", 2, true) };
        var bothEmpty = CrewAssignment.ApplyManifest(parts, Roster(), new Dictionary<string, IReadOnlyList<string>> { ["pod"] = new[] { "(empty)", "(empty)" } });
        Assert.Empty(bothEmpty);
        var bothDefault = CrewAssignment.ApplyManifest(parts, Roster(), new Dictionary<string, IReadOnlyList<string>> { ["pod"] = new[] { "(default)", "(default)" } });
        Assert.Equal(new[] { "Ada", "Bo" }, bothDefault["pod"]);
        var seated = CrewAssignment.ApplyManifest(parts, Roster(), new Dictionary<string, IReadOnlyList<string>> { ["pod"] = new[] { "Ada", "(default)" } });
        Assert.Equal(new[] { "Ada", "Bo" }, seated["pod"]);
    }

    [Fact]
    public void The_choice_survives_the_revert_record_and_comes_back_into_a_new_assignment()
    {
        var draft = Draft(out _);
        var crew = new EditorCrewAssignment(Roster());
        Assert.True(crew.Set(0, 1, 2, EditorCrewAssignment.Empty));
        var manifest = crew.LaunchManifest(draft, Capacity)!;
        var record = new RevertRecord("Pea", "", RevertRecord.VabFacility, "Pad", 0, "craft", manifest);
        var back = RevertRecord.FromNode(record.ToNode())!;
        var fresh = new EditorCrewAssignment(Roster());
        fresh.Restore(back.CrewManifest, draft, Capacity);
        Assert.Equal(new[] { EditorCrewAssignment.Auto, EditorCrewAssignment.Empty }, fresh.SeatsOf(0, 2));
        Assert.True(fresh.Chosen);
        Assert.Equal(1, fresh.OccupiedByEntryId(draft, Capacity).Values.Sum());
    }

    [Fact]
    public void A_new_assignment_adopts_the_choices_of_the_one_it_replaces_by_the_roster_it_now_has()
    {
        var old = new EditorCrewAssignment(Roster());
        Assert.True(old.Set(0, 0, 2, "Bo"));
        Assert.True(old.Set(0, 1, 2, EditorCrewAssignment.Empty));
        var next = new EditorCrewAssignment(Roster());
        next.Adopt(old);
        Assert.Equal(new[] { "Bo", EditorCrewAssignment.Empty }, next.SeatsOf(0, 2));
        var smaller = new EditorCrewAssignment(new CrewRoster(new[] { new CrewMember("Ada", CrewRole.Pilot, CrewStatus.Available) }));
        smaller.Adopt(old);
        Assert.Equal(new[] { EditorCrewAssignment.Auto, EditorCrewAssignment.Empty }, smaller.SeatsOf(0, 2));
    }

    [Fact]
    public void Nothing_aboard_and_no_probe_core_is_refused_with_the_reason()
    {
        var draft = Draft(out _);
        var crew = new EditorCrewAssignment(Roster());
        Assert.True(crew.Set(0, 0, 2, EditorCrewAssignment.Empty));
        Assert.True(crew.Set(0, 1, 2, EditorCrewAssignment.Empty));
        var refusal = crew.LaunchRefusal(draft, Capacity, _ => false);
        Assert.NotNull(refusal);
        Assert.Contains("probe core", refusal);
        Assert.Null(crew.LaunchRefusal(draft, Capacity, name => name == "pod")); // a probe core can fly it
        Assert.True(crew.Set(0, 1, 2, EditorCrewAssignment.Auto));
        Assert.Null(crew.LaunchRefusal(draft, Capacity, _ => false)); // someone sits in the default seat
    }
}
