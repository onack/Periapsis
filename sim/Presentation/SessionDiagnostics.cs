// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Config;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Presentation;

/// <summary>
/// Text for the logs both heads print: the craft summary at boot and the torque-balance dump. They read only session data
/// (and the last frame's force snapshot) and format it, so the Unity host and the Godot head log the same words.
/// Moved out of <c>DemoFreePlayHost</c> in plan 260; the wording is unchanged.
/// </summary>
public static class SessionDiagnostics
{
    /// <summary>
    /// The craft mass/thrust/TWR line followed by one line per tank, each already carrying its <c>[Periapsis]</c> prefix.
    /// Empty when the session has no vessel.
    /// </summary>
    public static IReadOnlyList<string> CraftSummaryLines(DemoFreePlaySession session)
    {
        Guard.ThrowIfNull(session);
        var lines = new List<string>();
        if (session.VesselCount <= 0)
            return lines;

        var inv = session.PrimaryInventory;
        var thrust = session.ThrustForceNewtons;
        var twr = session.InitialTWR;
        var dryMass = inv?.DryMassKg ?? 0;
        var totalMass = inv?.TotalMassKg ?? 0;
        lines.Add($"[Periapsis] Craft diag: dryMass={dryMass:F2}kg totalMass={totalMass:F2}kg " +
                  $"spawnThrust={thrust:F1}N (before staging) TWR={twr:F4} tanks={inv?.Tanks?.Count ?? 0}");
        if (inv != null)
        {
            foreach (var tank in inv.Tanks)
                lines.Add($"[Periapsis]   tank: {tank.Definition.Name} amount={tank.Amount:F1} " +
                          $"density={tank.Definition.DensityKgPerUnit:F4} mass={tank.ContentsMassKg:F2}kg");
        }
        return lines;
    }

    /// <summary>
    /// The contact and wheel-load readout both heads compare (plan 263): the contact radius and vessel radius, the loaded count, then one
    /// line per suspension element (kind, contact, compression against travel, load, slip, the surface it stands on) and the total load
    /// against the weight. Reads only session data, so the Unity harness and the Godot harness print the same numbers.
    /// </summary>
    public static string DescribeContacts(DemoFreePlaySession session)
    {
        Guard.ThrowIfNull(session);
        if (!session.TryPrimaryPhys(out var phys, out var body))
            return "no session / no primary physics";
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var contacts = session.ContactReadouts;
        var summary = session.LastContactSummary;
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(inv, "facility ready {0}; resting surface {1:F3} m; loaded {2}/{3}; hull points {4}, in contact {5}",
            session.FacilityCollisionReady, session.RestingFacilitySurfaceRadiusMetres, summary.LoadedContactCount, contacts.Count,
            session.HullPointCount, session.HullPointsInContact));
        if (session.TryGetPrimaryContactRadius(out var contact))
            sb.AppendLine(string.Format(inv, "contact radius {0:F3} m", contact));
        var theta = body.RotationAngleAt(session.UniversalTime);
        var radius = BodyFixedFrame.FromInertial(phys.Position, theta).Magnitude;
        sb.AppendLine(string.Format(inv, "vessel radius {0:F3} m", radius));

        var totalLoad = 0.0;
        foreach (var c in contacts)
        {
            totalLoad += c.LoadNewtons;
            var pct = c.TravelMetres > 0 ? c.CompressionMetres / c.TravelMetres * 100 : 0;
            sb.AppendLine(string.Format(inv,
                "  {0,-28} {1,-9} contact={2} comp {3:F1}/{4:F0} mm ({5:F1}%) load {6:F0} N slip {7:F3} m/s{8} on {9}",
                c.PartId, c.Kind, c.InContact ? "yes" : "no", c.CompressionMetres * 1000, c.TravelMetres * 1000, pct, c.LoadNewtons,
                c.SlipSpeedMetresPerSecond, c.BottomedOut ? " BOTTOMED" : "", c.SurfaceSource));
        }
        if (phys.Position.SqrMagnitude > 0)
        {
            var weight = phys.Mass * body.Mu / phys.Position.SqrMagnitude;
            sb.AppendLine(string.Format(inv, "total load {0:F0} N vs weight {1:F0} N (mass {2:F0} kg)", totalLoad, weight, phys.Mass));
        }
        return sb.ToString();
    }

    /// <summary>
    /// The torque-balance dump as a string (the F7 path and the harness both read it). Read it like this: a persistent
    /// rotation about a BODY axis that tracks thrust magnitude is a thrust line that misses the centre of mass; one that stays
    /// fixed in the WORLD while the craft turns points at a body/world frame confusion in the largest term.
    /// </summary>
    /// <param name="session">The session, or null (then a "no session" line).</param>
    /// <param name="lastFrame">The last captured render frame, or null; the force snapshot comes from its primary vessel.</param>
    public static string DescribeTorqueBalance(DemoFreePlaySession? session, RenderFrameSnapshot? lastFrame)
    {
        if (session == null)
            return "[Periapsis] no session (not in flight?)";

        var c = session.CurrentControls;
        var omega = session.AngularVelocity;
        var sb = new StringBuilder();
        sb.AppendLine("[Periapsis] ==== torque balance (body frame: X=pitch Y=yaw Z=roll) ====");
        sb.AppendLine($"  assist={session.StabilityAssistEnabled} rcs={session.RcsEnabled} " +
                      $"hold={session.StabilityHoldMode} dynamics={session.AttitudeDynamicsActive} " +
                      $"landed={session.IsLanded}");
        sb.AppendLine($"  stick pitch={c.PitchRate:F4} yaw={c.YawRate:F4} roll={c.RollRate:F4} " +
                      $"throttle={c.Throttle:F2}");
        sb.AppendLine($"  omega=({omega.X:F5}, {omega.Y:F5}, {omega.Z:F5}) rad/s  |{omega.Magnitude:F5}|");
        sb.AppendLine($"  I={session.MomentOfInertiaAboutCom:F0} kg.m2");

        var found = false;
        if (lastFrame != null)
        {
            foreach (var v in lastFrame.Vessels)
            {
                if (v.Index != DemoFreePlaySession.PrimaryVesselIndex || v.ForceSnapshot == null)
                    continue;
                found = true;
                var f = v.ForceSnapshot.Value;

                var thrustForce = f.ThrustAcceleration.SqrMagnitude > 0
                    ? f.ThrustAcceleration.Normalized * f.ThrustMagnitudeNewtons
                    : Vec3.Zero;

                var thrustM = Vec3.Cross(f.ThrustApplicationPointBodyFrame, thrustForce);
                var dragM = Vec3.Cross(f.DragApplicationPointBodyFrame, f.DragForce);
                var liftM = Vec3.Cross(f.LiftApplicationPointBodyFrame, f.LiftForce);

                sb.AppendLine($"  thrust {f.ThrustMagnitudeNewtons:F0} N at " +
                              $"({f.ThrustApplicationPointBodyFrame.X:F4}, {f.ThrustApplicationPointBodyFrame.Y:F4}, {f.ThrustApplicationPointBodyFrame.Z:F4})");
                sb.AppendLine($"  drag   {f.DragMagnitudeNewtons:F0} N at " +
                              $"({f.DragApplicationPointBodyFrame.X:F4}, {f.DragApplicationPointBodyFrame.Y:F4}, {f.DragApplicationPointBodyFrame.Z:F4})");
                sb.AppendLine($"  lift   {f.LiftMagnitudeNewtons:F0} N at " +
                              $"({f.LiftApplicationPointBodyFrame.X:F4}, {f.LiftApplicationPointBodyFrame.Y:F4}, {f.LiftApplicationPointBodyFrame.Z:F4})");
                sb.AppendLine($"  MOMENT thrust=({thrustM.X:F1}, {thrustM.Y:F1}, {thrustM.Z:F1}) |{thrustM.Magnitude:F1}|");
                sb.AppendLine($"  MOMENT drag  =({dragM.X:F1}, {dragM.Y:F1}, {dragM.Z:F1}) |{dragM.Magnitude:F1}|");
                sb.AppendLine($"  MOMENT lift  =({liftM.X:F1}, {liftM.Y:F1}, {liftM.Z:F1}) |{liftM.Magnitude:F1}|");
                sb.AppendLine($"  CONTROL wheels=({f.ReactionWheelTorque.X:F1}, {f.ReactionWheelTorque.Y:F1}, {f.ReactionWheelTorque.Z:F1}) |{f.ReactionWheelTorque.Magnitude:F1}|");
                sb.AppendLine($"  CONTROL gimbal=({f.GimbalTorque.X:F1}, {f.GimbalTorque.Y:F1}, {f.GimbalTorque.Z:F1}) |{f.GimbalTorque.Magnitude:F1}|");
                sb.AppendLine($"  CONTROL rcs   =({f.RcsTorque.X:F1}, {f.RcsTorque.Y:F1}, {f.RcsTorque.Z:F1}) |{f.RcsTorque.Magnitude:F1}|");
                sb.AppendLine($"  gimbal deflection pitch={v.GimbalPitchRadians:F5} yaw={v.GimbalYawRadians:F5} rad");
                break;
            }
        }

        if (!found)
            sb.AppendLine("  (no force snapshot for the primary vessel this frame)");

        return sb.ToString();
    }
}
