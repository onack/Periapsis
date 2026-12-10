// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 437: the home body's and its moon's constants as the install stores them, against the figures players read in the original's tracking
/// station and on community wikis (owner-observable evidence, as in docs/15). Every orbiting body's mu must also equal g x g0 x r^2.
/// </summary>
[Trait("Tier", "Install")]
public class BodyConstants437Tests
{
    [InstallFact]
    public void Home_body_and_moon_constants_match_the_published_figures_every_body_mu_is_g_r_squared_and_the_transfer_cost_is_about_1130()
    {
        var dir = KspCorpus.KspDataDirectoryRequired;
        var cat = InstallCache.BodiesFromInstall(dir);
        var kerbin = cat.GetByName("Kerbin")!;
        var mun = cat.GetByName("Mun")!;
        Assert.Equal(3.5316e12, kerbin.Physical.GravitationalParameter, 3.5316e12 * 1e-5);
        Assert.Equal(6.5138398e10, mun.Physical.GravitationalParameter, 6.5138398e10 * 1e-5);
        Assert.Equal(600_000, kerbin.Physical.RadiusMetres);
        Assert.Equal(200_000, mun.Physical.RadiusMetres);
        // The install stores g as a float32, so our mu and SOI sit within a few metres of the published figures.
        Assert.Equal(84_159_286, kerbin.SphereOfInfluence!.Value, 10.0);
        Assert.Equal(2_429_559, mun.SphereOfInfluence!.Value, 10.0);
        Assert.Equal(12_000_000, mun.Orbit!.SemiMajorAxisMetres, 1);
        Assert.Equal(0, mun.Orbit.Eccentricity, 6);
        Assert.Equal(13_599_840_256, kerbin.Orbit!.SemiMajorAxisMetres, 1);

        // Every orbiting body's mu is g x g0 x r^2, and every SOI lies inside its parent's.
        var count = 0;
        foreach (var name in new[] { "Moho", "Eve", "Gilly", "Kerbin", "Mun", "Minmus", "Duna", "Ike", "Dres", "Jool", "Laythe", "Vall", "Tylo", "Bop", "Pol", "Eeloo" })
        {
            var b = cat.GetByName(name)!;
            Assert.Equal(b.Physical.SurfaceGravityG * 9.80665 * b.Physical.RadiusMetres * b.Physical.RadiusMetres, b.Physical.GravitationalParameter, b.Physical.GravitationalParameter * 1e-12);
            Assert.InRange(b.Physical.SurfaceGravityG, 0.004, 1.8);
            var soi = b.SphereOfInfluence!.Value;
            Assert.True(soi > b.Physical.RadiusMetres, name);
            Assert.True(b.Parent!.SphereOfInfluence is not { } ps || soi < ps, name);
            count++;
        }
        Assert.Equal(16, count);

        // The ideal transfer and capture cost from a 100 km orbit is about 1130 m/s.
        var muK = kerbin.Physical.GravitationalParameter;
        var rMun = mun.Orbit.SemiMajorAxisMetres;
        var r1 = 700_000.0;
        var a = (r1 + rMun) / 2;
        var transfer = System.Math.Sqrt(muK * (2 / r1 - 1 / a)) - System.Math.Sqrt(muK / r1);
        var vArrive = System.Math.Sqrt(muK * (2 / rMun - 1 / a));
        var vInf = System.Math.Sqrt(muK / rMun) - vArrive;
        var muM = mun.Physical.GravitationalParameter;
        var rc = mun.Physical.RadiusMetres + 100_000;
        var capture = System.Math.Sqrt(vInf * vInf + 2 * muM / rc) - System.Math.Sqrt(muM / rc);
        Assert.InRange(transfer, 840, 843);
        Assert.InRange(capture, 284, 288);
        Assert.InRange(transfer + capture, 1120, 1135);
    }
}
