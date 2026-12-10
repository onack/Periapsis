// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 286: the rules the flight tools, the flight report and the force overlay share between the two heads, with hand-worked values.</summary>
public sealed class FlightToolRules286Tests
{
    [Theory]
    [InlineData(-1, 1, 3, 0)]
    [InlineData(0, 1, 3, 1)]
    [InlineData(0, -1, 3, 2)]
    [InlineData(1, -1, 1, 0)]
    public void Craft_focus_cycle_wraps_and_starts_before_the_first_vessel(int current, int direction, int count, int expected) =>
        Assert.Equal(expected, VesselFocusRules.NextCraft(current, direction, count));

    [Fact]
    public void Craft_focus_cycle_with_no_vessel_is_minus_one() => Assert.Equal(-1, VesselFocusRules.NextCraft(0, 1, 0));

    [Fact]
    public void Distances_and_countdowns_read_as_the_badges_do()
    {
        Assert.Equal("850 m", FlightToolText.Distance(850.0));
        Assert.Equal("40 m", FlightToolText.Distance(39.6));
        Assert.Equal("12.4 km", FlightToolText.Distance(12_400.0));
        Assert.Equal("T-42s", FlightToolText.Countdown(42.0));
        Assert.Equal("T-3m 20s", FlightToolText.Countdown(200.0));
        Assert.Equal("T-2h 05m", FlightToolText.Countdown(7500.0));
        Assert.Equal("T-4d 1h", FlightToolText.Countdown(4.2 * 21600));
        Assert.Equal("T-0s", FlightToolText.Countdown(-5.0));
        Assert.Equal("42s", FlightToolText.WaitTime(42.0));
        Assert.Equal("3m 05s", FlightToolText.WaitTime(185.0));
        Assert.Equal("2h 10m", FlightToolText.WaitTime(7800.0));
        Assert.Equal("4d 3h", FlightToolText.WaitTime(4 * 21600 + 3 * 3600 + 120.0));
    }

    private static VesselListEntry Row(int index, string name, VesselKind kind, bool controlled = false, double? distance = null, bool target = false, string? biome = null,
        VesselSituation situation = VesselSituation.Orbiting) =>
        new(index, name, kind, 5, "Home", situation, distance, controlled, target, !controlled, controlled ? "already controlled" : null, !controlled, biome);

    [Fact]
    public void Vessel_rows_read_as_the_unity_tool_does()
    {
        var own = Row(0, "Dock One", VesselKind.Craft, controlled: true, distance: 0);
        var near = Row(1, "Dock Two", VesselKind.Craft, distance: 40.2, target: true);
        var person = Row(2, "Val", VesselKind.Eva, distance: 12_500.0, situation: VesselSituation.Landed, biome: "Shores");
        var away = Row(3, "Probe", VesselKind.Craft, distance: null, situation: VesselSituation.Escaping);

        Assert.Equal("craft  Home  orbiting  controlled", VesselsToolModel.InfoLine(own));
        Assert.Equal("craft  Home  orbiting  40 m", VesselsToolModel.InfoLine(near));
        Assert.Equal("person  Home  landed  Shores  12.5 km", VesselsToolModel.InfoLine(person));
        Assert.Equal("craft  Home  escaping  other body", VesselsToolModel.InfoLine(away));
        Assert.Equal("4 vessels", VesselsToolModel.Header(4));
        Assert.Equal("1 vessel", VesselsToolModel.Header(1));
        Assert.Equal("", VesselsToolModel.Badge(1));
        Assert.Equal("2 ves", VesselsToolModel.Badge(2));
        Assert.Equal("flag", VesselsToolModel.KindText(VesselKind.Flag));
        Assert.Equal("clamp", VesselsToolModel.KindText(VesselKind.GroundFixture));
        Assert.Equal("sub-orbital", VesselsToolModel.SituationText(VesselSituation.SubOrbital));
    }

    [Fact]
    public void Vessel_signature_ignores_the_distance_and_follows_everything_else()
    {
        var a = new[] { Row(0, "A", VesselKind.Craft, controlled: true), Row(1, "B", VesselKind.Craft, distance: 40) };
        var closer = new[] { Row(0, "A", VesselKind.Craft, controlled: true), Row(1, "B", VesselKind.Craft, distance: 30) };
        var targeted = new[] { Row(0, "A", VesselKind.Craft, controlled: true), Row(1, "B", VesselKind.Craft, distance: 40, target: true) };

        Assert.Equal(VesselsToolModel.Signature(a), VesselsToolModel.Signature(closer));
        Assert.NotEqual(VesselsToolModel.Signature(a), VesselsToolModel.Signature(targeted));
    }

    [Fact]
    public void Transfer_result_carries_the_wait_the_delta_v_and_the_note()
    {
        Assert.Equal("transfer to Moon\nwait: 2h 10m  Dv: 826.9 m/s\n" + TransferToolModel.ApproximationNote, TransferToolModel.Result("Moon", 7800.0, 826.94));
        Assert.Equal("", TransferToolModel.Badge(null, 100.0));
        Assert.Equal("T-3m 20s", TransferToolModel.Badge(300.0, 100.0));
    }

    [Fact]
    public void Flight_report_rows_are_the_records_numbers_in_the_units_of_the_report()
    {
        var record = new FlightRecordSnapshot(true, 100, 3725.4, 312.46, 0.934, 12_345.0, 31.27, 4.81, 850.2, 12_000.0, 14, 9, FlightEndCause.Destroyed);
        var ended = new FlightEndedEvent(FlightEndCause.Destroyed, "Craft destroyed on impact", record);

        var report = FlightReportModel.Build(ended, fromRunway: false);

        Assert.Equal("Craft destroyed", report.Title);
        Assert.Equal("Craft destroyed on impact", report.Cause);
        Assert.Equal("Revert to pad", report.RevertLaunchLabel);
        Assert.Equal("Revert to VAB", report.RevertBuildingLabel);
        var expected = new[]
        {
            ("Flight time", "1:02:05"), ("Max speed", "312.5 m/s"), ("Max Mach", "0.93"), ("Max altitude", "12.3 km"), ("Max dynamic pressure", "31.3 kPa"),
            ("Max acceleration", "4.8 g"), ("Distance from launch", "850 m"), ("Furthest from launch", "12.0 km"), ("Parts", "9 of 14"),
        };
        Assert.Equal(expected.Length, report.Rows.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Item1, report.Rows[i].Key);
            Assert.Equal(expected[i].Item2, report.Rows[i].Value);
        }
    }

    [Fact]
    public void Flight_report_names_a_lost_command_and_the_runway_buildings()
    {
        var ended = new FlightEndedEvent(FlightEndCause.CommandLost, "No command part left", FlightRecordSnapshot.Empty);

        var report = FlightReportModel.Build(ended, fromRunway: true);

        Assert.Equal("Command lost", report.Title);
        Assert.Equal("Revert to runway", report.RevertLaunchLabel);
        Assert.Equal("Revert to Hangar", report.RevertBuildingLabel);
        Assert.Equal("0:00", report.Rows[0].Value);
        Assert.Equal("0 of 0", report.Rows[^1].Value);
    }

    [Theory]
    [InlineData(59.4, "0:59")]
    [InlineData(3600.0, "1:00:00")]
    [InlineData(-3.0, "0:00")]
    public void Flight_report_duration(double seconds, string expected) => Assert.Equal(expected, FlightReportModel.FormatDuration(seconds));

    [Fact]
    public void Force_arrow_length_is_linear_in_the_log_between_the_floor_and_the_ceiling()
    {
        Assert.Equal(0.1, ForceArrowRules.LogScaledLength(0.05), 9);
        Assert.Equal(10.0, ForceArrowRules.LogScaledLength(2e5), 9);
        // 1 kN: four of the six decades up from 0.1 N.
        Assert.Equal(0.1 + 4.0 / 6.0 * 9.9, ForceArrowRules.LogScaledLength(1000.0), 9);
        // 1 N: one of six.
        Assert.Equal(0.1 + 1.0 / 6.0 * 9.9, ForceArrowRules.LogScaledLength(1.0), 9);
    }

    [Theory]
    [InlineData(2.5e6, false, "2 MN")]
    [InlineData(5.0, false, "5.0 N")]
    [InlineData(0.15, false, "1.50E-001 N")]
    [InlineData(3.0e3, true, "3 kN·m")]
    public void Force_arrow_label(double magnitude, bool torque, string expected) => Assert.Equal(expected, ForceArrowRules.Label(magnitude, torque));

    [Fact]
    public void Force_arrows_leave_out_the_zero_vectors_and_carry_the_frames_through()
    {
        var snapshot = new VesselForceSnapshot(
            thrustAcceleration: new Vec3(0, 0, 50_000), thrustApplicationPointBodyFrame: new Vec3(0, -2, 0),
            dragForce: Vec3.Zero, dragApplicationPointBodyFrame: Vec3.Zero,
            liftForce: new Vec3(0, 300, 0), liftApplicationPointBodyFrame: new Vec3(0.5, 0, 0.2),
            gravityForce: new Vec3(0, -9800, 0),
            reactionWheelTorque: Vec3.Zero, gimbalTorque: new Vec3(0, 40, 0), rcsTorque: Vec3.Zero);

        var arrows = ForceArrowRules.Build(snapshot);

        Assert.Equal(new[] { "thrust", "lift", "gravity", "gimbal" }, arrows.Select(a => a.Key).ToArray());
        var thrust = arrows[0];
        Assert.False(thrust.IsTorque);
        Assert.Equal(new Vec3(0, 0, 50_000), thrust.Vector);
        Assert.Equal(new Vec3(0, -2, 0), thrust.PointBody);
        Assert.Equal(50_000.0, thrust.Magnitude, 6);
        Assert.Equal("50 kN", thrust.Label);
        Assert.Equal(1.0, thrust.Colour.R, 9);
        Assert.Equal(0.5, thrust.Colour.G, 9);
        var gravity = arrows[2];
        Assert.Equal(Vec3.Zero, gravity.PointBody);
        Assert.Equal("10 kN", gravity.Label);
        var gimbal = arrows[3];
        Assert.True(gimbal.IsTorque);
        Assert.Equal(Vec3.Zero, gimbal.PointBody);
        Assert.Equal("40.0 N·m", gimbal.Label);
        // The zero snapshot draws nothing.
        Assert.Empty(ForceArrowRules.Build(VesselForceSnapshot.Zero));
    }

}
