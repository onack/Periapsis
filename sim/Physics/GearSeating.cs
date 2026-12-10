// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Sim.Physics;

/// <summary>
/// Plan 611: where a wheeled craft stands at rest on level ground. A craft whose wheels are not at one height (the nose gear of the
/// Thunderbird reaches 14 cm lower than its main gear, the Ravenspear Mk3's 20 cm higher) rests on the two wheels whose line the
/// centre of mass lies between, pitched until both touch. Spawned level and dropped from half a metre, the lowest wheel hit alone,
/// the weight swung the craft about it, and the craft left the ground with its centre of mass behind the main gear and tipped
/// onto its tail.
/// </summary>
public static class GearSeating
{
    /// <summary>The most of the weight a single wheel may carry for the craft to be seated by this rule.</summary>
    public const double MaxSingleWheelShare = 0.6;

    /// <summary>How many wheels stand within 0.3 m (along the craft) of wheel <paramref name="index"/>, itself included (a pair of main gear counts two).</summary>
    private static int Group(IReadOnlyList<(double Along, double Depth)> points, int index)
    {
        var n = 0;
        foreach (var p in points)
            if (System.Math.Abs(p.Along - points[index].Along) < 0.3)
                n++;
        return n;
    }

    /// <summary>The pitch (nose up positive, radians) at which the craft rests, and how far the lowest wheel then hangs below the centre of mass.</summary>
    public readonly record struct Seat(double PitchRadians, double DepthBelowCentreMetres);

    /// <summary>
    /// Plan 2272: the level pose of a craft <see cref="Solve"/> cannot seat (no pair of wheels spans its centre of mass, or the pair needs a pitch past the cap):
    /// no pitch, and the deepest wheel foot at the ground. A spawn that leaves those feet where the aft clearance put them (a wheel's origin, not its foot)
    /// starts them under the runway, and the craft is thrown off it. Null with no points.
    /// </summary>
    public static Seat? Lowest(IReadOnlyList<(double Along, double Depth)> points)
    {
        if (points.Count == 0)
            return null;
        var depth = double.NegativeInfinity;
        foreach (var p in points)
            depth = System.Math.Max(depth, p.Depth);
        return new Seat(0.0, depth);
    }

    /// <summary>
    /// Plan 2272: true when a craft whose centre of mass sits at <paramref name="centreRadiusMetres"/> from the body centre would have its deepest
    /// wheel foot more than <paramref name="toleranceMetres"/> under the surface at <paramref name="surfaceRadiusMetres"/>. A craft that is not sunk
    /// keeps the placement it was given.
    /// </summary>
    public static bool FeetBelowSurface(IReadOnlyList<(double Along, double Depth)> points, double centreRadiusMetres, double surfaceRadiusMetres, double toleranceMetres)
    {
        var lowest = Lowest(points);
        return lowest is { } seat && centreRadiusMetres - seat.DepthBelowCentreMetres < surfaceRadiusMetres - toleranceMetres;
    }

    /// <summary>
    /// The resting pose on <paramref name="points"/>, the wheels' ground-contact points in a level frame about the centre of mass
    /// (<c>Along</c> forward, <c>Depth</c> below the centre of mass). The rigid craft rests on the pair of points that spans the centre of
    /// mass (one ahead of it, one behind it) with no third point lower; pitching it so that pair is level is exact for a flat ground.
    /// Null when no pair qualifies (every wheel on one side of the centre of mass) or the pitch would exceed <paramref name="maxPitchRadians"/>.
    /// </summary>
    public static Seat? Solve(IReadOnlyList<(double Along, double Depth)> points, double maxPitchRadians)
    {
        Seat? best = null;
        for (var i = 0; i < points.Count; i++)
        {
            for (var j = 0; j < points.Count; j++)
            {
                if (points[j].Along - points[i].Along < 1e-6)
                    continue;
                var theta = System.Math.Atan((points[i].Depth - points[j].Depth) / (points[i].Along - points[j].Along));
                if (System.Math.Abs(theta) > maxPitchRadians)
                    continue;
                var c = System.Math.Cos(theta);
                var s = System.Math.Sin(theta);
                // Depth' = depth cos - along sin; along' = along cos + depth sin. The sign of depth sin: a point below (depth > 0) moves forward on a nose-up pitch.
                var alongI = points[i].Along * c + points[i].Depth * s;
                var alongJ = points[j].Along * c + points[j].Depth * s;
                if (alongI > 1e-9 || alongJ < -1e-9)
                    continue;
                var depth = points[i].Depth * c - points[i].Along * s;
                var lowest = true;
                for (var k = 0; k < points.Count && lowest; k++)
                    if (points[k].Depth * c - points[k].Along * s > depth + 1e-6)
                        lowest = false;
                if (!lowest)
                    continue;
                // A single wheel that would carry more than half the weight on its own is not a plane's gear (a lone nose wheel beside the centre of mass): the rest of that craft is not settled by this rule.
                var shareI = alongJ / (alongJ - alongI);
                var shareJ = 1.0 - shareI;
                if (shareI / Group(points, i) > MaxSingleWheelShare || shareJ / Group(points, j) > MaxSingleWheelShare)
                    continue;
                if (best is null || System.Math.Abs(theta) < System.Math.Abs(best.Value.PitchRadians))
                    best = new Seat(theta, depth);
            }
        }
        return best;
    }
}
