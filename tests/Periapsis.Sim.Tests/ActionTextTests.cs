// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1539: the shared words of the part window's action list come from the string table (the active language is not changed here: other tests read English labels in parallel).</summary>
public class ActionTextTests
{
    [Fact]
    public void The_shared_reasons_are_the_table_texts()
    {
        Assert.Equal(OwnText.Get("#PERI_act_not_controlled"), ActionText.NotControlled);
        Assert.DoesNotContain(OwnText.Prefix, ActionText.NotControlled);
    }

    [Theory]
    [InlineData("panel")]
    [InlineData("antenna")]
    [InlineData("radiator")]
    [InlineData("leg")]
    [InlineData("gear")]
    [InlineData("drill")]
    public void Every_deployable_has_a_deploy_and_a_retract_label_that_differ(string noun)
    {
        Assert.DoesNotContain(OwnText.Prefix, ActionText.Deploy(noun));
        Assert.DoesNotContain(OwnText.Prefix, ActionText.Retract(noun));
        Assert.NotEqual(ActionText.Deploy(noun), ActionText.Retract(noun));
    }
}
