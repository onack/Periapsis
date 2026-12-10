// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2169: the mods' GUI pass (their OnGUI calls) is one a rendered frame. Under physics warp a frame runs several ticks; the session tells the provider that only the last
/// tick of a frame draws (<see cref="IExternalModuleProvider.SetGuiPassDue"/>), where it used to run the pass in every tick (5x warp: two to three passes a frame).
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ExternalGuiPassPerFrameTests : System.IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    [Fact]
    public void A_warped_frame_draws_after_its_last_tick_only_and_any_other_step_draws()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        var provider = new RecordingProvider();
        ExternalModules.Provider = provider;

        // A step taken by hand (a test, the hub) is a frame of its own.
        s.Step(0.02);
        Assert.Equal(new[] { true }, provider.Due);

        // 5x physics warp with a 40 ms frame: more ticks than a frame may run, so three of them.
        provider.Due.Clear();
        var ticks = s.StepFrame(0.04, 5.0);
        Assert.True(ticks >= 2, $"the frame must run several ticks for the check to mean anything (ran {ticks})");
        Assert.Equal(ticks, provider.Due.Count);
        for (var i = 0; i < provider.Due.Count - 1; i++)
            Assert.False(provider.Due[i], $"tick {i} of {ticks} is not the frame's last");
        Assert.True(provider.Due[^1], "the last tick of the frame draws");

        // And the next step by hand draws again (the frame's flag does not stay).
        provider.Due.Clear();
        s.Step(0.02);
        Assert.Equal(new[] { true }, provider.Due);
    }

    private sealed class RecordingProvider : IExternalModuleProvider
    {
        private bool _due = true;

        /// <summary>What the session said before each step.</summary>
        public List<bool> Due { get; } = new();

        public bool WantsFlightSteps => true;

        public void SetGuiPassDue(bool due) => _due = due;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => Due.Add(_due);

        public ExternalPartScale? PartScale(Periapsis.Data.Parts.PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;
    }
}
