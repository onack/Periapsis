// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2080: a space centre or station clock step (the hub's warp with a craft kept behind it) is not a flight. The external modules' flight step must not
/// run for it, because that step enters the flight scene and the mods' flight windows come back in the hub.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class ClockStepOutsideFlightTests : System.IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    [Fact]
    public void A_clock_step_outside_the_flight_does_not_step_the_providers_flight()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        var provider = new FlightStepProvider();
        ExternalModules.Provider = provider;

        s.ClockStepOutsideFlight = true;
        s.Step(0.02);
        Assert.Equal(0, provider.FlightSteps);

        s.ClockStepOutsideFlight = false;
        s.Step(0.02);
        Assert.True(provider.FlightSteps > 0, "a flight step with the flag off must still reach the provider (the fixture steps nothing otherwise)");
    }

    /// <summary>
    /// Plan 2322: a clock step outside the flight gives the provider its scene's tick on the game clock (the step's seconds, the session's universal time
    /// and the warp rate), and still no flight step.
    /// </summary>
    [Fact]
    public void A_clock_step_outside_the_flight_ticks_the_providers_scene_on_the_game_clock()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        var provider = new FlightStepProvider();
        ExternalModules.Provider = provider;

        s.ClockStepOutsideFlight = true;
        s.Step(0.5, 1000.0);
        Assert.Equal(1, provider.ClockSteps);
        Assert.Equal(0.5, provider.LastClockSeconds, 1e-9);
        Assert.Equal(1000.0, provider.LastClockWarp, 1e-9);
        Assert.Equal(s.UniversalTime, provider.LastClockUt, 1e-6);
        Assert.Equal(0, provider.FlightSteps);
    }

    private sealed class FlightStepProvider : IExternalModuleProvider
    {
        public int FlightSteps { get; private set; }

        public int ClockSteps { get; private set; }

        public double LastClockSeconds { get; private set; }

        public double LastClockUt { get; private set; }

        public double LastClockWarp { get; private set; }

        public void StepClock(double seconds, double universalTime, double warpRate)
        {
            ClockSteps++;
            LastClockSeconds = seconds;
            LastClockUt = universalTime;
            LastClockWarp = warpRate;
        }

        /// <summary>A mod made only of addons and scenarios: the flight steps it with the controlled vessel (plan 1642).</summary>
        public bool WantsFlightSteps => true;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => FlightSteps++;

        public ExternalPartScale? PartScale(Periapsis.Data.Parts.PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;
    }
}
