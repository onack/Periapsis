// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 213: space-centre buildings count as their own biome while touched.</summary>
public sealed class FacilityBiomes213Tests
{
    private const string SpinningBodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    // ---- the rules ------------------------------------------------------------------------------

    [Fact]
    public void Nothing_touched_is_no_facility_and_one_facility_is_picked()
    {
        Assert.Null(FacilityBiomes.Pick(Array.Empty<string?>()));
        Assert.Null(FacilityBiomes.Pick(new string?[] { null, "" }));
        Assert.Equal("Runway", FacilityBiomes.Pick(new string?[] { "Runway", "Runway" }));
    }

    [Fact]
    public void The_facility_with_most_contacts_wins()
    {
        var picked = FacilityBiomes.Pick(new string?[] { "LaunchPad", "Runway", "Runway", "LaunchPad", "Runway" });
        Assert.Equal("Runway", picked);
    }

    [Fact]
    public void A_tie_goes_to_the_earlier_listed_facility()
    {
        Assert.Equal("LaunchPad", FacilityBiomes.Pick(new string?[] { "LaunchPad", "Runway", "Runway", "LaunchPad" }));
        Assert.Equal("Runway", FacilityBiomes.Pick(new string?[] { "Runway", "LaunchPad", "LaunchPad", "Runway" }));
    }

    [Fact]
    public void Connector_pieces_never_count()
    {
        Assert.True(FacilityBiomes.IsConnectorPiece("KSCGrounds_ground_1"));
        Assert.False(FacilityBiomes.IsConnectorPiece("LaunchPad"));
        // Three connector contacts do not outvote one building, and alone they name nothing.
        Assert.Equal("Runway", FacilityBiomes.Pick(new string?[] { "Paths_a", "Paths_a", "Paths_a", "Runway" }));
        Assert.Null(FacilityBiomes.Pick(new string?[] { "Paths_a", "Paths_b" }));
    }

    [Theory]
    [InlineData("LaunchPad", "Launch Pad")]
    [InlineData("Runway", "Runway")]
    [InlineData("VehicleAssemblyBuilding", "Vehicle Assembly Building")]
    public void Display_text_splits_at_capitals(string name, string expected)
    {
        Assert.Equal(expected, FacilityBiomes.DisplayName(name));
    }

    [Fact]
    public void The_pseudo_biome_carries_name_key_and_split_display_text()
    {
        var result = FacilityBiomes.ToResult("LaunchPad");
        Assert.Equal("LaunchPad", result.Name);
        Assert.Equal("LaunchPad", result.Key);
        Assert.Equal("Launch Pad", result.DisplayName);
        Assert.True(result.IsFacility);
        Assert.False(new BiomeResult("Shores", "Shores", "Shores").IsFacility);
    }

    // ---- the session ----------------------------------------------------------------------------

    private static DemoFreePlaySession OnPad() =>
        TestCraftHelper.CreateSession(
            spawnOnPad: true,
            bodyId: 2,
            bodiesConfigText: SpinningBodyText,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());

    private static DemoFreePlaySession LandedOffThePad()
    {
        var session = OnPad();
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(session.UniversalTime);
        var fixedPos = BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = fixedPos.Normalized;
        var seed = System.Math.Abs(up.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
        var tangent = (seed - up * Vec3.Dot(seed, up)).Normalized;
        session.SetPrimaryPhysics(phys with { Position = BodyFixedFrame.ToInertial(fixedPos + tangent * 500.0, theta) });
        for (var i = 0; i < 600 && !session.IsLanded; i++)
            session.Step(1.0 / 60.0);
        Assert.True(session.IsLanded, "setup failed: craft never landed away from the pad");
        Assert.False(session.StandingOnPadDeck);
        return session;
    }

    [Fact]
    public void Resting_on_the_pad_deck_reports_the_launch_pad_without_any_probe_contact()
    {
        var session = OnPad();
        session.Step(1.0 / 60.0);
        Assert.True(session.StandingOnPadDeck);

        var biome = session.BiomeOfVessel(DemoFreePlaySession.PrimaryVesselIndex);
        Assert.NotNull(biome);
        Assert.True(biome!.Value.IsFacility);
        Assert.Equal("LaunchPad", biome.Value.Name);
        Assert.Equal("Launch Pad", biome.Value.DisplayName);
        Assert.Equal("Launch Pad", session.CurrentBiome?.DisplayName);
    }

    [Fact]
    public void Off_the_pad_with_no_contact_is_not_a_facility()
    {
        var session = LandedOffThePad();
        Assert.Null(session.TouchedFacility());
        Assert.Null(session.BiomeOfVessel(DemoFreePlaySession.PrimaryVesselIndex));
    }

    [Fact]
    public void A_probe_report_of_the_runway_names_it_and_an_empty_report_returns_to_the_map()
    {
        var session = LandedOffThePad();

        session.ReportFacilityTouch(new string?[] { "Runway", "Runway" });
        Assert.Equal("Runway", session.BiomeOfVessel(DemoFreePlaySession.PrimaryVesselIndex)!.Value.Name);

        session.ReportFacilityTouch(Array.Empty<string?>());
        Assert.Null(session.TouchedFacility());

        // A connector-only report names no facility.
        session.ReportFacilityTouch(new string?[] { "Paths_ground_1" });
        Assert.Null(session.TouchedFacility());
    }

    [Fact]
    public void The_pad_deck_and_a_probe_building_tie_to_the_building_listed_first()
    {
        var session = OnPad();
        session.Step(1.0 / 60.0);
        // One probe contact on another building ties the pad deck's one; the probe's list comes first.
        session.ReportFacilityTouch(new string?[] { "VehicleAssemblyBuilding" });
        Assert.Equal("VehicleAssemblyBuilding", session.TouchedFacility());
        // Two contacts on the tower-side pad geometry outvote it.
        session.ReportFacilityTouch(new string?[] { "VehicleAssemblyBuilding", "LaunchPad", "LaunchPad" });
        Assert.Equal("LaunchPad", session.TouchedFacility());
    }
}
