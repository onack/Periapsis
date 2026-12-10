// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1417: the <c>DialogBox</c> behaviour of Contract Configurator: story dialogs raised on a contract's accept, a parameter's completion and the contract's success, once each, and the validator's checks of a box.</summary>
public class ConfigContractDialogTests
{
    private const string Story = @"
CONTRACT_TYPE
{
    name = Story
    title = Story
    targetBody = Home
    PARAMETER
    {
        name = Fly
        type = VesselParameterGroup
        PARAMETER
        {
            name = Up
            type = Orbit
            targetBody = Home
        }
    }
    BEHAVIOUR
    {
        type = DialogBox
        DIALOG_BOX
        {
            title = Hello
            condition = CONTRACT_ACCEPTED
            position = CENTER
            width = 0.5
            INSTRUCTOR
            {
                name = Instructor_Gene
                animation = true_nodA
            }
            TEXT
            {
                text = Welcome, let us begin.\nGood luck.
                textColor = #FF0000
            }
        }
        DIALOG_BOX
        {
            title = Second
            condition = PARAMETER_COMPLETED
            parameter = Fly
            KERBAL
            {
                characterName = Jebediah
            }
            BREAK
            {
            }
            TEXT
            {
                text = Well flown.
            }
        }
        DIALOG_BOX
        {
            condition = CONTRACT_SUCCESS
            TEXT
            {
                text = Done.
            }
        }
        DIALOG_BOX
        {
            condition = CONTRACT_FAILED
            TEXT
            {
                text = Never shown here.
            }
        }
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    private static ContractFixture Rig(string config, List<ContractDialog> shown)
    {
        var f = new ContractFixture(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });
        var set = Load(config);
        f.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
        f.Engine.ConfigWorldProvider = () =>
        {
            var world = ConfigWorld.From(f.BuildWorld());
            world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
            return world;
        };
        f.Engine.Dialog += shown.Add;
        return f;
    }

    private static VesselObservation Orbiter() =>
        new("a", "Home", ContractSituation.Orbiting, 100000, 0, 0, 120000, 100000, 5.0, false, Array.Empty<string>(), Array.Empty<PartRef>(), Array.Empty<PartRef>(), "Ship", 0, null, null, null, null, null, Pid: "a");

    [Fact]
    public void Dialogs_show_on_the_accept_the_parameter_and_the_success_each_once_in_order()
    {
        var shown = new List<ContractDialog>();
        var f = Rig(Story, shown);
        f.Engine.RefreshOffers(f.Ut, replace: true);
        var offer = f.Engine.Offered.First(c => c.TypeName == "Story");
        Assert.Empty(shown);
        Assert.Null(f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>()));
        var first = Assert.Single(shown);
        Assert.Equal("Hello", first.Title);
        Assert.Equal("CENTER", first.Position);
        Assert.Equal(0.5, first.Width, 1e-9);
        Assert.Equal(DialogBlockKind.Instructor, first.Blocks[0].Kind);
        Assert.Equal("Instructor_Gene", first.Blocks[0].Name);
        Assert.Equal("true_nodA", first.Blocks[0].Animation);
        Assert.Equal("Welcome, let us begin.\nGood luck.", first.Blocks[1].Text);
        Assert.Equal("#FF0000", first.Blocks[1].Color);
        f.Engine.Observe(f.Ut + 1, new[] { Orbiter() });
        f.Engine.Observe(f.Ut + 2, new[] { Orbiter() });
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.Equal(new[] { "Hello", "Second", "" }, shown.Select(d => d.Title));
        Assert.Equal(new[] { DialogBlockKind.Kerbal, DialogBlockKind.Break, DialogBlockKind.Text }, shown[1].Blocks.Select(b => b.Kind));
        Assert.Equal("Jebediah", shown[1].Blocks[0].Name);
        Assert.Equal(0.8, shown[1].Width, 1e-9);
        Assert.Equal("LEFT", shown[1].Position);
        Assert.Equal("Done.", shown[2].Blocks[0].Text);

        // Shown dialogs are remembered by the save (merged from Shown_dialogs_are_remembered_by_the_save).
        f.Engine.Book.CopyFrom(ContractBook.FromJson(f.Engine.Book.ToJson()));
        Assert.Contains("dialog:CONTRACT_ACCEPTED:", f.Engine.Book.Find(offer.Id)!.Config!.Fired);
    }

    [Fact]
    public void A_box_with_a_mistake_is_reported_and_not_shown()
    {
        var bad = Story.Replace("condition = CONTRACT_SUCCESS", "condition = CONTRACT_SUCCES").Replace("name = Instructor_Gene", "name = Instructor_Genee");
        var set = Load(bad);
        var behaviour = set.Types.First().Root.Of(ConfigNodeKind.Behaviour).First();
        var problems = ConfigDialogs.Check(behaviour);
        Assert.Contains(problems, p => p.Detail == "DIALOG_BOX.condition CONTRACT_SUCCES");
        Assert.Contains(problems, p => p.Detail == "INSTRUCTOR.name Instructor_Genee");
        var shown = new List<ContractDialog>();
        var f = Rig(bad, shown);
        f.Engine.RefreshOffers(f.Ut, replace: true);
        var offer = f.Engine.Offered.First(c => c.TypeName == "Story");
        f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>());
        Assert.Empty(shown); // the accept's box has the bad adviser
    }

}
