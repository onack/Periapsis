// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

public sealed class PerWheelBrake397Tests
{
    [Fact]
    public void NoList_EveryWheelFollowsTheBrakeInput_and_a_list_brakes_only_the_listed_wheels_whatever_the_input()
    {
        Assert.True(new DriveCommand(0, 0, true).BrakesWheel("a"));
        Assert.False(new DriveCommand(0, 0, false).BrakesWheel("a"));

        var set = new HashSet<string> { "a" };
        var command = new DriveCommand(0, 0, true, set);
        Assert.True(command.BrakesWheel("a"));
        Assert.False(command.BrakesWheel("b"));
        Assert.True(new DriveCommand(0, 0, false, set).BrakesWheel("a"));
    }
}

[Trait("Tier", "Install")]
public sealed class PerWheelBrakeSession397Tests
{
    [InstallFact]
    public void ABrakeTakenOutOfTheBrakesGroup_DoesNotBrakeWithTheBrakeKey_AndABrakeInACustomGroupBrakesWithThatGroup()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var result = Periapsis.Sim.Presentation.FlightSessionBootstrap.Create(new Periapsis.Sim.Presentation.FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "SPH", "Crater Crawler.craft"), Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), AltitudeMetres = 100_000,
        });
        var s = result.Session;
        const int p = Periapsis.Sim.Presentation.DemoFreePlaySession.PrimaryVesselIndex;
        var brakes = new List<(string Part, Periapsis.Sim.Craft.CatalogueAction Action)>();
        foreach (var part in s.World.Vessels[p].AssemblyParts!)
            foreach (var (action, _) in s.PartActionGroups(p, part.PartInstanceId))
                if (action.Kind == Periapsis.Sim.Craft.PartActionKind.WheelBrake)
                    brakes.Add((part.PartInstanceId, action));
        Assert.True(brakes.Count >= 2, "wheels with brakes: " + brakes.Count);
        var method = typeof(Periapsis.Sim.Presentation.DemoFreePlaySession).GetMethod("WheelBrakeParts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        ISet<string>? Read() => (ISet<string>?)method.Invoke(s, null);

        Assert.Null(Read()); // no assignments: every wheel follows the brake input
        s.BrakeLatched = true;

        var assignments = new Dictionary<string, Periapsis.Sim.Craft.ActionAssignments>
        {
            [brakes[0].Part] = Periapsis.Sim.Craft.ActionCatalogue.Set(null, brakes[0].Action, Periapsis.Sim.Craft.ActionGroupFlags.None),
            [brakes[1].Part] = Periapsis.Sim.Craft.ActionCatalogue.Set(null, brakes[1].Action, Periapsis.Sim.Craft.ActionGroupFlags.Custom01),
        };
        s.World.SetActionAssignments(p, assignments);
        var braked = Read()!;
        Assert.DoesNotContain(brakes[0].Part, braked); // out of every group: never brakes
        Assert.DoesNotContain(brakes[1].Part, braked); // Custom01 is off
        foreach (var other in brakes.Skip(2))
            Assert.Contains(other.Part, braked);       // still in Brakes, which is latched on

        s.World.SetActionGroups(p, (s.World.Vessels[p].ActionGroups ?? Periapsis.Sim.Craft.ActionGroupStates.AllOff).With(Periapsis.Sim.Craft.ActionGroupFlags.Custom01, true, 5));
        Assert.Contains(brakes[1].Part, Read()!);
        Assert.DoesNotContain(brakes[0].Part, Read()!);
    }
}
