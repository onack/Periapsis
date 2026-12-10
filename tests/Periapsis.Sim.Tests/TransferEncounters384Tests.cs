// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Vessel;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 384: the transfer planner's aim, checked by propagating the planned node through the patched conics: the departure node must produce an
/// encounter with the target body whose closest approach is within a band, from circular and elliptical parking orbits, for the coplanar moon
/// and for the inclined one (planned in-plane, with the relative inclination reported). Bodies are the install's (ids 5 home body, 6 and 7 its
/// moons, <c>docs/06</c> section 3).
/// </summary>
[Trait("Tier", "Install")]
public class TransferEncounters384Tests
{
    private const int HomeId = 5;
    private const int MajorMoonId = 6;
    private const int MinorMoonId = 7;

    /// <summary>The closest approach the plan must reach, from the target centre (m).</summary>
    private const double ClosestApproachBandMetres = 1.0e6;

    private readonly ITestOutputHelper _output;

    public TransferEncounters384Tests(ITestOutputHelper output) => _output = output;

    private static IReadOnlyList<BodyRecord>? LoadBodies()
    {
        var data = KspCorpus.KspDataDirectory;
        if (data == null)
            return null;
        var catalogue = InstallCache.BodiesFromInstall(data);
        var text = Periapsis.Data.Scene.StockBodyConfigGenerator.Generate(catalogue, data);
        return BodyCatalogueConfig.Parse(text).ToList();
    }

    private static BodyRecord Find(IReadOnlyList<BodyRecord> bodies, int id) => bodies.First(b => b.Id == id);

    private static RailsVessel Parking(IReadOnlyList<BodyRecord> bodies, double periAltitude, double apoAltitude, double ut, double inclinationDegrees = 0.0)
    {
        var radius = Find(bodies, HomeId).EquatorialRadius!.Value;
        var rp = radius + periAltitude;
        var ra = radius + apoAltitude;
        var a = 0.5 * (rp + ra);
        var e = (ra - rp) / (ra + rp);
        // Elements deliberately not at the vessel's time (epoch 0, vessel at ut): the planner must use the state at the burn.
        var el = new OrbitalElements(a, e, inclinationDegrees * System.Math.PI / 180.0, 0.7, 0.3, 2.0, Epoch: 0, BodyRefId: HomeId);
        return new RailsVessel(HomeId, el, ut);
    }

    /// <summary>Plans the transfer, applies the departure node and walks the patched conics; returns the closest approach to the target (m) or null for no encounter.</summary>
    private double? Encounter(IReadOnlyList<BodyRecord> bodies, RailsVessel vessel, int targetId, out HohmannPlanToBodyResult plan)
    {
        Assert.True(HohmannPlanner.TryPlanToBody(vessel, bodies, targetId, out var result, out var failure), failure);
        plan = result!.Value;
        var node = plan.Node1;
        var home = Find(bodies, HomeId);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var atBurn = new RailsVessel(HomeId, vessel.Elements, node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(
            atBurn, bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        var path = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 2048, home.EquatorialRadius!.Value);
        _output.WriteLine($"target {targetId}: wait {plan.WaitTime:F0} s, dv {node.DeltaVPrograde:F1} m/s, inclination {plan.RelativeInclinationRadians * 180 / System.Math.PI:F2} deg, "
            + $"transfer {plan.Transfer.TransferTime:F0} s, next body {path.NextBodyId}, patches {path.Patches.Count}");
        foreach (var patch in path.Patches)
        {
            if (patch.BodyId != targetId)
                continue;
            var body = Find(bodies, patch.BodyId);
            if (!PatchGeometry.TryPeriapsis(body.Mu, patch, out var radius, out var ut, out _))
                return null;
            _output.WriteLine($"  closest approach {radius / 1000:F0} km of body {patch.BodyId} at UT {ut:F0} (entry {patch.EntryUt:F0})");
            return radius;
        }
        return null;
    }

    [InstallTheory]
    [InlineData(100e3, 100e3, MajorMoonId)]
    [InlineData(100e3, 200e3, MajorMoonId)]
    public void Planned_node_encounters_the_target(double peri, double apo, int targetId)
    {
        var bodies = LoadBodies();
        if (bodies == null)
            return;
        var vessel = Parking(bodies, peri, apo, ut: 123456.0);
        var closest = Encounter(bodies, vessel, targetId, out _);
        Assert.NotNull(closest);
        Assert.True(closest!.Value < ClosestApproachBandMetres, $"closest approach {closest.Value / 1000:F0} km");
        Assert.True(closest.Value > Find(bodies, targetId).EquatorialRadius!.Value, "the path clears the surface");
    }

    [InstallFact]
    public void Plan_does_not_depend_on_the_time_of_planning()
    {
        var bodies = LoadBodies();
        if (bodies == null)
            return;
        foreach (var ut in new[] { 0.0, 5000.0, 987654.0, 3.2e6 })
        {
            var closest = Encounter(bodies, Parking(bodies, 100e3, 200e3, ut), MajorMoonId, out _);
            Assert.NotNull(closest);
            Assert.True(closest!.Value < ClosestApproachBandMetres, $"ut {ut}: closest approach {closest.Value / 1000:F0} km");
        }
    }

    /// <summary>
    /// Owner decision, 2026-11-01 (plan 1260): the default, fastest plan to an inclined moon may MISS it. What it promises is the in-plane aim: the transfer's far apsis is at the target's orbital radius
    /// and, at arrival, at the same angle in the craft's orbit plane as the target's position projected into that plane. No out-of-plane aiming (no normal burn) is wanted.
    /// </summary>
    [InstallTheory]
    [InlineData(100e3, 100e3)]
    [InlineData(100e3, 200e3)]
    public void Fastest_plan_to_the_inclined_moon_puts_the_apoapsis_where_the_target_is_in_the_craft_plane(double peri, double apo)
    {
        var bodies = LoadBodies();
        if (bodies == null)
            return;
        var vessel = Parking(bodies, peri, apo, ut: 123456.0);
        Assert.True(HohmannPlanner.TryPlanToBody(vessel, bodies, MinorMoonId, out var result, out var failure), failure);
        var plan = result!.Value;
        var node = plan.Node1;
        var home = Find(bodies, HomeId);
        var moon = Find(bodies, MinorMoonId).Ephemeris!.Value.Elements;
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var atBurn = new RailsVessel(HomeId, vessel.Elements, node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(atBurn, bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        Assert.Equal(0.0, node.DeltaVNormal, 6); // no plane change
        var el = after.Elements;
        var arrivalUt = node.UniversalTime + plan.Transfer.TransferTime;

        // The far apsis is at the target's orbital radius.
        var apoapsisRadius = TwoBody.ApoapsisRadius(el.SemiMajorAxis, el.Eccentricity);
        Assert.InRange(apoapsisRadius / moon.SemiMajorAxis, 0.99, 1.01);

        // In the craft's plane, the apoapsis direction at arrival and the moon's projected direction agree.
        var state = TwoBody.StateFromElements(home.Mu, el, node.UniversalTime);
        var hHat = Vec3.Cross(state.Position, state.Velocity).Normalized;
        var apsis = TwoBody.StateFromElements(home.Mu, el, arrivalUt).Position;
        var target = TwoBody.StateFromElements(home.Mu, moon, arrivalUt).Position;
        target -= hHat * Vec3.Dot(target, hHat);
        var angle = System.Math.Acos(System.Math.Clamp(Vec3.Dot(apsis.Normalized, target.Normalized), -1.0, 1.0));
        _output.WriteLine($"apoapsis radius {apoapsisRadius / 1000:F0} km (target {moon.SemiMajorAxis / 1000:F0} km), in-plane angle {angle * 180 / System.Math.PI:F3} deg, wait {plan.WaitTime:F0} s");
        Assert.True(angle < 1.0 * System.Math.PI / 180.0, $"in-plane angle {angle * 180 / System.Math.PI:F2} deg");
    }

    /// <summary>The option "wait for an in-plane window" keeps the encounter with the inclined moon (where it finds a window: the target near the plane at arrival).</summary>
    [InstallTheory]
    [InlineData(100e3, 100e3)]
    public void In_plane_option_encounters_the_inclined_moon(double peri, double apo)
    {
        var bodies = LoadBodies();
        if (bodies == null)
            return;
        var vessel = Parking(bodies, peri, apo, ut: 123456.0);
        Assert.True(HohmannPlanner.TryPlanToBody(vessel, bodies, MinorMoonId, out var result, out var failure, waitForInPlaneWindow: true), failure);
        var node = result!.Value.Node1;
        var home = Find(bodies, HomeId);
        var (pos, vel) = BodyPropagator.ComputeAll(bodies, node.UniversalTime);
        var after = RailsPropagator.ApplyImpulsiveDeltaVLocal(new RailsVessel(HomeId, vessel.Elements, node.UniversalTime), bodies, pos, node.DeltaVPrograde, node.DeltaVNormal, node.DeltaVRadial, vel);
        var path = ForwardOrbitPath.Sample(after, bodies, pos, vel, node.UniversalTime, 2048, home.EquatorialRadius!.Value);
        var patch = path.Patches.FirstOrDefault(p => p.BodyId == MinorMoonId);
        Assert.NotNull(patch);
        Assert.True(PatchGeometry.TryPeriapsis(Find(bodies, MinorMoonId).Mu, patch!, out var radius, out _, out _));
        Assert.True(radius < ClosestApproachBandMetres, $"closest approach {radius / 1000:F0} km");
    }

    [InstallFact]
    public void Inclined_target_reports_the_relative_inclination()
    {
        var bodies = LoadBodies();
        if (bodies == null)
            return;
        var minor = Find(bodies, MinorMoonId).Ephemeris!.Value.Elements;
        var vessel = Parking(bodies, 100e3, 100e3, 5000.0);
        Encounter(bodies, vessel, MinorMoonId, out var plan);
        Assert.True(plan.RelativeInclinationRadians > 0.05, "the moon orbit plane differs from the equatorial parking orbit");
        Assert.True(System.Math.Abs(plan.RelativeInclinationRadians - minor.Inclination) < 0.05);
    }
}
