// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 705: a body seen up close gets no hover name; one seen from afar does.</summary>
public class MapHoverName705Tests
{
    [Theory]
    [InlineData(249.0, 1000.0, true)]
    [InlineData(250.0, 1000.0, false)]
    public void The_hover_name_shows_only_for_a_body_seen_from_afar(double radiusPixels, double viewHeight, bool shown) =>
        Assert.Equal(shown, MapCameraRules.HoverNameAllowed(radiusPixels, viewHeight));
}
