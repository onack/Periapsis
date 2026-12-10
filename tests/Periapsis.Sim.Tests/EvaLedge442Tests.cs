// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 442: a person who walks or runs off the edge of a deck (runway, pad) falls to the lower ground and stands on it, instead of carrying on in the air.</summary>
public class EvaLedge442Tests
{
    private readonly ITestOutputHelper _output;

    public EvaLedge442Tests(ITestOutputHelper output) => _output = output;

    /// <summary>A deck whose edge is a line across the walking direction: the top plane before it, a lower plane past it.</summary>
    private sealed class LedgeProbe : IGroundProbe
    {
        private readonly PlaneGroundProbe _top, _low;
        private readonly Vec3 _origin, _direction;
        private readonly double _edge;

        public LedgeProbe(Vec3 topPoint, Vec3 up, Vec3 direction, double edgeMetres, double dropMetres)
        {
            _top = new PlaneGroundProbe(topPoint, up);
            _low = new PlaneGroundProbe(topPoint - up * dropMetres, up);
            _origin = topPoint;
            _direction = direction;
            _edge = edgeMetres;
        }

        public bool TryCast(Vec3 origin, Vec3 unitDirection, double maxLength, out GroundHit hit)
            => (Vec3.Dot(origin - _origin, _direction) < _edge ? _top : _low).TryCast(origin, unitDirection, maxLength, out hit);
    }

    private static DemoFreePlaySession Outside()
    {
        var session = EvaSessionTests.CreatePodOnTheGround();
        Assert.Null(session.GoEva(session.PrimaryCrew.Values.Single().Single()));
        for (var i = 0; i < 50; i++)
            session.Step(0.02);
        Assert.True(session.EvaOnGround);
        return session;
    }

    private static Vec3 BodyFixed(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
    }

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(6.0, 0.0)]
    [InlineData(6.0, 1.0)]
    public void Stepping_off_an_edge_drops_to_the_lower_ground_and_stands_there(double drop, double run)
    {
        var s = Outside();
        // Which way is forward: walk a moment and measure.
        // (Forward -1 walks away from the pod; the run key only runs forward, so the runner turns round first.)
        var forward = run > 0 ? 1.0 : -1.0;
        if (run > 0)
            for (var i = 0; i < 80; i++)
            {
                s.SetEvaInputOverride(new EvaInput(Turn: 1), 1);
                s.Step(0.02);
            }
        var start = BodyFixed(s);
        for (var i = 0; i < 25; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: forward), 1);
            s.Step(0.02);
        }
        var direction = (BodyFixed(s) - start).Normalized;
        var here = BodyFixed(s);
        var up = here.Normalized;
        s.SetEvaGroundProbeOverride(new LedgeProbe(here - up * EvaMotion.RadiusMetres, up, direction, 3.0, drop));

        var left = false;
        for (var i = 0; i < 400; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: forward, Up: run), 1);
            s.Step(0.02);
            if (!s.EvaOnGround)
                left = true;
        }
        s.SetEvaInputOverride(EvaInput.None, 1);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        var end = BodyFixed(s);
        var below = Vec3.Dot(here - end, up);
        _output.WriteLine($"drop {drop}, run {run}: left the ground {left}, now {below:F2} m below the start, on ground {s.EvaOnGround}, crashed {s.IsCrashed}");
        Assert.True(left, "the ledge should be left");
        Assert.True(s.EvaOnGround);
        Assert.False(s.IsCrashed);
        Assert.InRange(below, drop - 0.1, drop + 0.1);
    }

    [Fact]
    public void A_slab_in_the_collision_world_is_ground_only_where_it_is_and_the_edge_drops_to_the_terrain()
    {
        var s = Outside();
        var start = BodyFixed(s);
        for (var i = 0; i < 25; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: -1), 1);
            s.Step(0.02);
        }
        var here = BodyFixed(s);
        var up = here.Normalized;
        var d = (here - start);
        d = (d - up * Vec3.Dot(d, up)).Normalized;
        var side = Vec3.Cross(up, d).Normalized;
        // A 1 m high slab whose top is 1 m above the terrain, reaching 3 m ahead of here and 30 m behind.
        var world = new Periapsis.Sim.Collision.FacilityCollisionWorld();
        var centre = here - up * EvaMotion.RadiusMetres + up * 0.5 - d * 13.5;
        world.AddBox("slab", true, -1, null, centre, d, up, side, new Vec3(16.5, 0.5, 20));
        s.AttachSurfaceCollision(2, world);
        s.TryPrimaryPhys(out var now, out var body);
        var inertial = BodyFixedFrame.ToInertial(here + up * 1.0, body.RotationAngleAt(now.UniversalTime));
        s.SetPrimaryPhysics(new Periapsis.Sim.Physics.PhysicsState(2, inertial, BodyFixedFrame.SurfaceVelocity(inertial, body.RotationPeriod), now.UniversalTime, 90));
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        _output.WriteLine($"on slab: ground {s.EvaOnGround}, clearance {s.LastEvaClearanceMetres}, world shapes {world.Shapes.Count}, up {Vec3.Dot(BodyFixed(s) - here, up):F3}");
        Assert.True(s.EvaOnGround);
        var onSlab = Vec3.Dot(BodyFixed(s), BodyFixed(s).Normalized) - Vec3.Dot(here, up);
        Assert.InRange(onSlab, 0.9, 1.1);
        for (var i = 0; i < 400; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: -1), 1);
            s.Step(0.02);
        }
        s.SetEvaInputOverride(EvaInput.None, 1);
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
        var below = Vec3.Dot(here - BodyFixed(s), up);
        _output.WriteLine($"slab: now {below:F2} m below the slab-top start height, on ground {s.EvaOnGround}");
        Assert.True(s.EvaOnGround);
        Assert.InRange(below, -0.1, 0.1); // back at the terrain height they started the slab test from
    }
}
