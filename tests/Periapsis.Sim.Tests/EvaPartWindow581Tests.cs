// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 581: the part window of another craft's part, opened by a person outside, offers that person's actions (reach-gated), never "not controlled".</summary>
[Trait("Tier", "Install")]
public class EvaPartWindow581Tests
{
    private static (DemoFreePlaySession S, int Craft, string Goo, string Thermo)? Fixture()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session!;
        for (var i = 0; i < 100; i++) s.Step(0.02);
        var parts = s.World.Vessels[0].AssemblyParts!;
        var goo = parts.First(p => p.PartName == "GooExperiment").PartInstanceId;
        var thermo = parts.First(p => p.PartName == "sensorThermometer").PartInstanceId;
        var name = s.PrimaryCrew.Values.First().First();
        s.EvaStartsOnLadder = false;
        Assert.Null(s.GoEva(name));
        var craft = Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == Periapsis.Sim.World.VesselKind.Craft);
        return (s, craft, goo, thermo);
    }

    [InstallFact]
    public void Install_WindowOfTheCraftsPartsOffersTheEvaActions_NeverNotControlled()
    {
        if (Fixture() is not { } f)
            return;
        var (s, craft, goo, thermo) = f;
        Assert.Null(s.PlaceEvaNearPart(craft, thermo, 0.4));

        var thermoActions = s.GetAvailableActions(craft, thermo);
        Assert.NotEmpty(thermoActions);
        Assert.DoesNotContain(thermoActions, a => a.DisabledReason == "not controlled");
        var run = thermoActions.First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.True(run.Enabled, run.DisabledReason);

        // Take data through the window's own action path: run, then take.
        Assert.Null(s.ExecuteAction(craft, thermo, run.ActionId));
        s.DismissScienceDialog();
        var take = s.GetAvailableActions(craft, thermo).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceTakePrefix, StringComparison.Ordinal));
        Assert.True(take.Enabled, take.DisabledReason);
        Assert.Null(s.ExecuteAction(craft, thermo, take.ActionId));

        var gooActions = s.GetAvailableActions(craft, goo);
        Assert.DoesNotContain(gooActions, a => a.DisabledReason == "not controlled");
        Assert.Contains(gooActions, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// Plan 2178 (owner 2026-12-08): a person outside beside a crewed pod gets no row that needs the craft under control (greyed "not controlled"), and no Go EVA, Transfer crew or Transfer resources row. The reach-gated science rows stay.
    /// </summary>
    [InstallFact]
    public void Install_PersonOutsideBesideCrewedPod_HasNoControlRowsAndNoGoEvaOrTransfer()
    {
        if (Fixture() is not { } f)
            return;
        var (s, craft, _, thermo) = f;
        var pod = s.World.Vessels[craft].AssemblyParts!.First(p => p.PartName.StartsWith("mk1pod", StringComparison.Ordinal)).PartInstanceId;
        Assert.Null(s.PlaceEvaNearPart(craft, pod, 0.4));

        var podActions = s.GetAvailableActions(craft, pod);
        Assert.DoesNotContain(podActions, a => a.DisabledReason == ActionText.NotControlled);
        Assert.DoesNotContain(podActions, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionTransferCrewPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(podActions, a => a.ActionId == DemoFreePlaySession.ActionTransferResources);
        Assert.DoesNotContain(podActions, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionGoEvaPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(podActions, a => a.ActionId == DemoFreePlaySession.ActionControlFromHere);

        Assert.Null(s.PlaceEvaNearPart(craft, thermo, 0.4));
        var thermoActions = s.GetAvailableActions(craft, thermo);
        Assert.DoesNotContain(thermoActions, a => a.DisabledReason == ActionText.NotControlled);
        Assert.Contains(thermoActions, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
    }

    [InstallFact]
    public void Install_OutOfReach_GreysTheActionsWithTheReason()
    {
        if (Fixture() is not { } f)
            return;
        var (s, craft, _, thermo) = f;
        Assert.Null(s.PlaceEvaNearPart(craft, thermo, 0.4));
        var far = s.GetAvailableActions(craft, thermo).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.True(far.Enabled);
        // Walk far away: the person is moved a long way off the craft.
        Assert.Null(s.PlaceEvaNearPart(craft, thermo, 60.0));
        var run = s.GetAvailableActions(craft, thermo).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.False(run.Enabled);
        Assert.Equal(ActionText.TooFar, run.DisabledReason);
    }

    [InstallFact]
    public void Install_DeployAndStageActions_AreReachGatedOrSayWhy()
    {
        if (Fixture() is not { } f)
            return;
        var (s, craft, _, _) = f;
        foreach (var part in s.World.Vessels[craft].AssemblyParts!)
        {
            Assert.Null(s.PlaceEvaNearPart(craft, part.PartInstanceId, 0.4));
            foreach (var a in s.GetAvailableActions(craft, part.PartInstanceId))
                Assert.NotEqual("not controlled", a.DisabledReason);
        }
    }

    /// <summary>
    /// Plan 2167 (owner): the person's own menu has no Take data, Discard Sample or Discard Report entries (two held results gave "Take data" twice); each result's Review window
    /// offers Reset (the discard) and Take data instead.
    /// </summary>
    [InstallFact]
    public void Install_PersonHoldingTwoResults_HasNoTakeOrDiscardEntries_TheReviewWindowOffersThem()
    {
        if (Fixture() is not { } f)
            return;
        var s = f.S;
        var person = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts![0].PartInstanceId;
        for (var i = 0; i < 50; i++) s.Step(0.02);
        foreach (var k in new[] { 0, 1 }) // the surface sample and the EVA report
        {
            var run = s.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, person).First(a => a.ActionId == DemoFreePlaySession.ActionScienceRunPrefix + k);
            Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, person, run.ActionId));
            s.DismissScienceDialog();
        }
        var menu = s.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, person);
        Assert.Equal(2, menu.Count(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceReviewPrefix, StringComparison.Ordinal)));
        Assert.DoesNotContain(menu, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceTakePrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(menu, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceResetPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(menu, a => a.Label.Contains("Take data", StringComparison.OrdinalIgnoreCase) || a.Label.Contains("Discard", StringComparison.OrdinalIgnoreCase));

        Assert.Null(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, person, DemoFreePlaySession.ActionScienceReviewPrefix + "1"));
        var dialog = s.BuildScienceDialog(s.PendingScienceDialog!)!;
        var buttons = dialog.Entries.Single().Buttons;
        Assert.Contains(buttons, b => b.Id == ScienceDialogButton.Reset && b.Enabled);
        Assert.Contains(buttons, b => b.Id == ScienceDialogButton.Take && b.Enabled);
    }

    /// <summary>
    /// Plan 2167 (owner): a pod or experiment of the craft shows Take data once to a person in reach, and no Discard entry for the result it holds (the Review window has Reset).
    /// </summary>
    [InstallFact]
    public void Install_CraftPartShowsTakeDataOnce_AndNoDiscardEntry_ToAPersonInReach()
    {
        if (Fixture() is not { } f)
            return;
        var (s, craft, _, thermo) = f;
        Assert.Null(s.PlaceEvaNearPart(craft, thermo, 0.4));
        var run = s.GetAvailableActions(craft, thermo).First(a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceRunPrefix, StringComparison.Ordinal));
        Assert.Null(s.ExecuteAction(craft, thermo, run.ActionId));
        s.DismissScienceDialog();
        var menu = s.GetAvailableActions(craft, thermo);
        Assert.Single(menu, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceTakePrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(menu, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceResetPrefix, StringComparison.Ordinal));
        Assert.Single(menu, a => a.ActionId.StartsWith(DemoFreePlaySession.ActionScienceReviewPrefix, StringComparison.Ordinal));

        // The cockpit (a container) offers the container's Take data once as well.
        var pod = s.World.Vessels[craft].AssemblyParts!.First(p => p.PartName.StartsWith("mk1pod", StringComparison.Ordinal)).PartInstanceId;
        Assert.Null(s.PlaceEvaNearPart(craft, pod, 0.4));
        Assert.Single(s.GetAvailableActions(craft, pod), a => a.ActionId == DemoFreePlaySession.ActionScienceContainerCollect);
    }
}
