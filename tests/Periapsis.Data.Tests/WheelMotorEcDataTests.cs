// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Rover wheel motor EC rates (docs/22 §3.5; plan 076 carried into 077). Synthetic part configs only.
/// </summary>
public class WheelMotorEcDataTests
{
    private const string Parts = """
        PART
        {
            name = test.motorWheel
            MODULE
            {
                name = ModuleWheelMotor
                idleDrain = 0.0
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 2.5
                }
            }
        }
        PART
        {
            name = test.steerMotorWheel
            MODULE
            {
                name = ModuleWheelMotorSteering
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 5.0
                }
            }
        }
        PART
        {
            name = test.freeWheel
            MODULE
            {
                name = ModuleWheelBase
            }
        }
        PART
        {
            name = test.otherResourceMotor
            MODULE
            {
                name = ModuleWheelMotor
                RESOURCE
                {
                    name = LiquidFuel
                    rate = 1.0
                }
            }
        }
        """;

    [Fact]
    public void Reads_the_ElectricCharge_rate_of_both_motor_modules()
    {
        var byName = WheelMotorEcData.BuildByPartName(PartCatalogue.FromText(Parts).Parts);

        Assert.Equal(2.5, byName["test_motorWheel"].EcRatePerSecond, 9);
        Assert.Equal(5.0, byName["test_steerMotorWheel"].EcRatePerSecond, 9);

        // Parts without a motor, or without an EC rate, are absent.
        Assert.False(byName.ContainsKey("test_freeWheel"));
        Assert.False(byName.ContainsKey("test_otherResourceMotor"));
    }
}
