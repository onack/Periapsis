// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 627: a planted flag is named (and carries a plaque) from a dialog; both are saved, the flag stays renameable, and a blank name is never kept.</summary>
public class FlagNaming627Tests
{
    private static DemoFreePlaySession OutsideOnTheGround()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        for (var i = 0; i < 50; i++)
            session.Step(0.02);
        return session;
    }

    [Fact]
    public void NameAndPlaque_RoundTripThroughASave_AndAFlagCanBeRenamedLater()
    {
        var session = OutsideOnTheGround();
        Assert.Null(session.PlantFlag("Tranquil Corner", null, "One small step"));
        var index = session.VesselCount - 1;
        Assert.Equal("Tranquil Corner", session.World.Vessels[index].Vessel.Name);

        var loaded = World.World.FromFlightSave(session.World.ToFlightSaveText(), session.World.Bodies);
        var flag = Assert.Single(loaded.Vessels, v => v.Kind == VesselKind.Flag);
        Assert.Equal("Tranquil Corner", flag.Vessel.Name);
        Assert.Equal("One small step", flag.PlaqueText);

        Assert.Null(session.EditFlag(index, "Second Name", "New words"));
        var again = World.World.FromFlightSave(session.World.ToFlightSaveText(), session.World.Bodies);
        var renamed = Assert.Single(again.Vessels, v => v.Kind == VesselKind.Flag);
        Assert.Equal("Second Name", renamed.Vessel.Name);
        Assert.Equal("New words", renamed.PlaqueText);
        Assert.Equal(VesselKind.Flag, renamed.Kind);
        // Every vessel can be renamed, but only a craft has a type to choose.
        Assert.Null(session.RenameVesselTo(index, "Pole Two"));
        Assert.Equal("Pole Two", session.World.Vessels[index].Vessel.Name);
        Assert.NotNull(session.SetVesselTypeTo(index, "Probe"));
    }

    [Fact]
    public void ABlankName_IsDefaulted_WhenPlanting_AndRefused_WhenRenaming()
    {
        var session = OutsideOnTheGround();
        var expected = session.DefaultFlagName();
        Assert.Equal("Flag 1", expected);
        Assert.Null(session.PlantFlag("   ", null, ""));
        var index = session.VesselCount - 1;
        Assert.Equal(expected, session.World.Vessels[index].Vessel.Name);
        Assert.Null(session.World.Vessels[index].PlaqueText);

        Assert.NotNull(session.EditFlag(index, "  ", "x"));
        Assert.Equal(expected, session.World.Vessels[index].Vessel.Name);
        Assert.NotNull(session.RenameVesselTo(index, ""));
    }

    [Fact]
    public void TheFlagAction_AsksFirstWhenAHeadListens_AndPlantsTheDefaultWhenNoneDoes()
    {
        var session = OutsideOnTheGround();
        var before = session.VesselCount;
        string? asked = null;
        session.FlagNamePrompt = name => asked = name;
        Assert.Null(session.RequestPlantFlag());
        Assert.Equal("Flag 1", asked);
        Assert.Equal(before, session.VesselCount); // nothing planted until the dialog's OK

        session.FlagNamePrompt = null;
        Assert.Null(session.RequestPlantFlag());
        Assert.Equal(before + 1, session.VesselCount);
        Assert.Equal("Flag 1", session.World.Vessels[session.VesselCount - 1].Vessel.Name);
    }

}
