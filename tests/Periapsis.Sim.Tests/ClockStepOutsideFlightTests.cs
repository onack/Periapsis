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

    private sealed class FlightStepProvider : IExternalModuleProvider
    {
        public int FlightSteps { get; private set; }

        /// <summary>A mod made only of addons and scenarios: the flight steps it with the controlled vessel (plan 1642).</summary>
        public bool WantsFlightSteps => true;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels) => FlightSteps++;

        public ExternalPartScale? PartScale(Periapsis.Data.Parts.PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) => null;
    }
}
