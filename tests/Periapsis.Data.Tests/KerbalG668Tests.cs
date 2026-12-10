// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Physics;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 668: the crew g-load keys of the install's <c>Physics.cfg</c>.</summary>
[Trait("Tier", "Install")]
public class KerbalG668Tests
{
    [InstallFact]
    public void The_install_physics_file_carries_the_defaults_and_a_changed_copy_reads_its_new_values()
    {
        var root = KspCorpus.InstallRoot;
        if (root is null)
            return; // no reference install on this machine
        var g = PhysicsConfig.ParseFile(System.IO.Path.Combine(root, "Physics.cfg")).KerbalG;
        Assert.Equal(new KerbalGSettings(), g);
        Assert.Equal(900.0, g.Offset, 9);
        Assert.Equal(60000.0, g.LossThreshold, 9);
        Assert.True(g.ClampGExperienced);

        // A file with other values and a false clamp reads them.
        var text = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "Physics.cfg"));
        var changed = text.Replace("kerbalGOffset = 900", "kerbalGOffset = 1200").Replace("kerbalGClampGExperienced = True", "kerbalGClampGExperienced = False");
        var edited = PhysicsConfig.Parse(changed).KerbalG;
        Assert.Equal(1200.0, edited.Offset, 9);
        Assert.False(edited.ClampGExperienced);
        Assert.Equal(60000.0, edited.LossThreshold, 9);
    }
}
