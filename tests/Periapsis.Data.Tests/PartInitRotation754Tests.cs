// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 754 (owner, 2026-10-29): the LT-1 landing strut surface-mounted with its plate tilted outward. The part's <c>initRotation</c> fixes the plate's normal: measured on the stock craft that carry the
/// struts (a leg on a tank's side), the rotation the original gave the leg takes that normal onto the tank's outward normal, while the config's <c>node_attach</c> direction is the same vector with Y negated.
/// </summary>
public class PartInitRotation754Tests
{
    private static ConfigNode PartWith(params (string Key, string Value)[] pairs)
    {
        var text = "PART\n{\n" + string.Join("\n", pairs.Select(p => $"\t{p.Key} = {p.Value}")) + "\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        return Assert.IsType<ConfigNode>(result.File!.Elements[0]);
    }

    [Theory]
    [InlineData("92.098920000, -0.1879652,-0.9640219,-0.1879652", 0.0, -0.3756781, 0.9267502)] // the LT-1 (landingLeg1)
    public void The_plate_direction_is_the_inverse_init_rotation_of_minus_x(string initRotation, double x, double y, double z)
    {
        var node = PartWith(("name", "leg"), ("initRotation", initRotation));
        Assert.True(PartInitRotation.TryPlateDirection(node, out var direction));
        Assert.Equal(x, direction.X, 4);
        Assert.Equal(y, direction.Y, 4);
        Assert.Equal(z, direction.Z, 4);
    }

    [Fact]
    public void A_part_without_an_init_rotation_has_no_plate_direction_and_keeps_its_node_direction()
    {
        var node = PartWith(("name", "miniLandingLeg"), ("node_attach", "0.0256775, 0.05144107, 0.0, 1.0, 0.0, 0.0"));
        Assert.False(PartInitRotation.TryPlateDirection(node, out _));
        var nodes = AttachmentNode.ParseAll(node);
        Assert.Equal(1.0, nodes[0].DirX, 9);
        // Merged from A_malformed_init_rotation_is_ignored.
        Assert.False(PartInitRotation.TryPlateDirection(PartWith(("name", "x"), ("initRotation", "92, 0, 1")), out _));
        Assert.False(PartInitRotation.TryPlateDirection(PartWith(("name", "x"), ("initRotation", "a, b, c, d")), out _));
        Assert.False(PartInitRotation.TryPlateDirection(PartWith(("name", "x"), ("initRotation", "90, 0, 0, 0")), out _));
    }
}
