// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Time;

namespace Periapsis.Sim.Presentation;

/// <summary>Plan 327: the space-centre hub's clock, the local solar time at the stock pad and the next local morning. Both heads read these.</summary>
public sealed partial class DemoFreePlaySession
{
    /// <summary>Local solar time of the morning the hub's "warp to day" button goes to, as a fraction of the solar day: 08:00, the sun about 30 degrees up at the equator (the height a new game starts at), so the morning is already day.</summary>
    public const double HubMorningDayFraction = 1.0 / 3.0;

    private static double PadLongitudeRadians => StockPadLongitudeDegrees * System.Math.PI / 180.0;

    /// <summary>The local solar time at the stock pad now as a fraction of the solar day (0.5 is noon).</summary>
    public double PadSolarDayFraction => SiteDaylight.SolarDayFraction(World.Bodies, PadBodyId, PadLongitudeRadians, World.UniversalTime);

    /// <summary>The local solar time at the stock pad now, "HH:MM" on a 24-hour clock.</summary>
    public string PadSolarTimeText => SiteDaylight.FormatSolarDayFraction(PadSolarDayFraction);

    /// <summary>Plan 2349: the pad body's rotation period in seconds (sidereal; the solar day is within a fraction of a percent of it), or null when it does not rotate.</summary>
    public double? PadRotationPeriodSeconds
    {
        get
        {
            foreach (var body in World.Bodies)
            {
                if (body.Id == PadBodyId)
                    return body.RotationPeriod;
            }
            return null;
        }
    }

    /// <summary>
    /// Plan 786: whether the hub can run its clock on rails now. True when the session grants any on-rails rate (above the physics rates): a craft in orbit, even low,
    /// where the altitude limit only lowers the top step, or on the ground. False only for a craft in the air or otherwise barred from rails warp.
    /// The sun button's skip is one conic propagation per frame, so it does not depend on the top step being granted.
    /// </summary>
    public bool CanWarpOnRails()
    {
        foreach (var step in TimeWarp.Steps)
        {
            if (!TimeWarp.AllowsPhysics(step) && ClampWarpRate(step) > TimeWarp.PhysicsMaxRate)
                return true;
        }
        return false;
    }

    /// <summary>The universal time of the next local morning at the stock pad (strictly after now).</summary>
    public double NextPadMorningUniversalTime() =>
        NextPadSolarUniversalTime(HubMorningDayFraction);

    /// <summary>Plan 2127: the universal time the stock pad's local solar time next reaches <paramref name="dayFraction"/> of the solar day (0.5 is noon), strictly after now; a harness uses it to put the sun high over the site.</summary>
    public double NextPadSolarUniversalTime(double dayFraction) =>
        SiteDaylight.NextUtWithSolarDayFraction(World.Bodies, PadBodyId, PadLongitudeRadians, World.UniversalTime, dayFraction);
}
