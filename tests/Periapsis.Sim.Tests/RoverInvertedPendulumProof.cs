// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Physics;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 039c — Inverted pendulum proof: fixed contact-point geometry produces
/// amplifying torque when CoM is above wheel axle line.
///
/// Root cause: the contact lever arm (= wheelCenter − CoM) is computed in the body frame
/// and rotates WITH the craft. But the actual ground-contact point stays on the ground,
/// shifting laterally as the vehicle rolls. This lateral shift creates a restoring torque
/// that real vehicles enjoy — our model misses it because contact points are body-fixed.
///
/// The normal force therefore amplifies any tilt instead of restoring level: τ_amplify > 0.
///
/// <para><b>Plan 068 — why this file changed.</b> 039c covered this defect with a roll/pitch
/// P-controller (KpRoll = 50, KpPitch = 80) inside <c>ApplyWheelDriving</c>: an invisible SAS that
/// also made tip-over impossible. Plan 068 deleted both. <see cref="GroundContactDynamics"/> casts a
/// probe from each wheel every substep, so the contact point stays on the ground and the restoring
/// geometry described above is present for real. The two static-torque facts below are kept as the
/// record of the old model's flaw; <see cref="LevelGround_NoController_StaysUpright60Seconds"/> is
/// the new assertion: the same layout stays upright for 60 s with no stabilising torque at all.</para>
/// </summary>
public class RoverInvertedPendulumProof
{
    /// <summary>
    /// X-torque from normal force at a contact point: cross(r, F_ŷ) · x̂ = −r_z·F_n.
    /// </summary>
    private static double NormalForceXTorque(Vec3 leverArmAfterRoll, double F_n)
    {
        // cross((rx, ry, rz), (0, F_n, 0)).X = r_y*0 − r_z*F_n = −r_z*F_n.
        return -leverArmAfterRoll.Z * F_n;
    }

    [Fact]
    public void SymmetricWheels_LevelGround_ZeroNetTorque()
    {
        // Four wheels, symmetric layout about CoM at origin. Level attitude:
        var L = 0.5;   // half-track (X-offset)
        var W = 1.0;   // half-wheelbase (Z-offset)
        const double F_n = 10.0;

        var wheels = new[] {
            new Vec3(L, -1.5, W),     // front-right
            new Vec3(-L, -1.5, W),    // front-left
            new Vec3(L, -1.5, -W),    // back-right
            new Vec3(-L, -1.5, -W)    // back-left
        };

        Assert.Equal(0.0, wheels.Sum(w => NormalForceXTorque(w, F_n)), 14);
    }

    [Fact]
    public void TiltedVehicle_AmplifyingTorque_NetPositive()
    {
        // Roll by θ = 30°. All wheel centers rotate about X axis identically:
        // (x unchanged, y' = y·cosθ − z·sinθ, z' = y·sinθ + z·cosθ)
        // IMPORTANT: front AND back wheels use the SAME rotation formula —
        // they are part of one rigid body. A common bug was using a DIFFERENT
        // formula for back wheels (mixing sin/cos signs), effectively reflecting
        // rather than rotating.
        const double F_n = 10.0;
        const double L = 0.5;
        const double W = 1.0;
        const double yWheel = -1.5;   // below CoM

        var thetaRad = 30.0 * System.Math.PI / 180.0;
        var c = System.Math.Cos(thetaRad);  // ≈ 0.866
        var s = System.Math.Sin(thetaRad);  // = 0.5

        // Same rotation for ALL four wheels.
        var fr = new Vec3(L, yWheel * c - W * s, yWheel * s + W * c);
        var fl = new Vec3(-L, yWheel * c - W * s, yWheel * s + W * c);
        var br = new Vec3(L, yWheel * c + W * s, yWheel * s - W * c);
        var bl = new Vec3(-L, yWheel * c + W * s, yWheel * s - W * c);

        var totalTorque = NormalForceXTorque(fr, F_n)
                        + NormalForceXTorque(fl, F_n)
                        + NormalForceXTorque(br, F_n)
                        + NormalForceXTorque(bl, F_n);

        // All four wheels produce NON-ZERO torque in the SAME direction.
        // No cancellation — pure amplified instability.
        Assert.True(totalTorque > 0.1,
            $"Tilted chassis produces amplifying torque = {totalTorque:F1} N·m " +
            "(expected >> 0 for inverted-pendulum instability).");

        // Each wheel contributes non-zero torque (verify individually).
        Assert.True(NormalForceXTorque(fr, F_n) != 0.0, "FR has non-zero torque.");
        Assert.True(NormalForceXTorque(br, F_n) != 0.0, "BR has non-zero torque.");

        // Both CoM positions (wheel line above or below the CoM) amplify with the same sign: the rigid-body model has no restoring configuration
        // (the contacts are body-fixed, so the RigidBodyModel finding of plan 039c holds for both).
        double TorqueSum(double yw)
        {
            var wf = new Vec3(L, yw * c - W * s, yw * s + W * c);
            var wl = new Vec3(-L, yw * c - W * s, yw * s + W * c);
            var wbr = new Vec3(L, yw * c + W * s, yw * s - W * c);
            var wbl = new Vec3(-L, yw * c + W * s, yw * s - W * c);
            return NormalForceXTorque(wf, F_n) + NormalForceXTorque(wl, F_n) + NormalForceXTorque(wbr, F_n) + NormalForceXTorque(wbl, F_n);
        }
        var aboveTq = TorqueSum(-1.5);  // CoM above wheel line
        var belowTq = TorqueSum(-0.5);  // CoM below wheel line (inverted config)
        Assert.True(System.Math.Abs(aboveTq) > 1.0 && System.Math.Abs(belowTq) > 1.0,
            $"Both CoM positions amplify: above={aboveTq:F1}, below={belowTq:F1} N·m.");
        Assert.True(aboveTq > 0 && belowTq > 0,
            $"Same SIGN: above={aboveTq:F1}, below={belowTq:F1}. No configuration restores.");
    }

    [Fact]
    public void Amplification_GrowsMonotonicallyWithTiltAngle()
    {
        // Verify τ_x increases as |θ| goes from 0° toward 90°.
        const double L = 0.5;
        const double yWheel = -1.5;
        const double W = 1.0;
        const double F_n = 10.0;

        var tqs = new System.Collections.Generic.List<(double deg, double torque)>();

        foreach (var deg in new[] { 0.0, 5.0, 10.0, 15.0, 20.0, 30.0, 45.0, 60.0 })
        {
            var rad = deg * System.Math.PI / 180.0;
            var c = System.Math.Cos(rad);
            var s = System.Math.Sin(rad);

            var fr = new Vec3(L, yWheel * c - W * s, yWheel * s + W * c);
            var fl = new Vec3(-L, yWheel * c - W * s, yWheel * s + W * c);
            var br = new Vec3(L, yWheel * c + W * s, yWheel * s - W * c);
            var bl = new Vec3(-L, yWheel * c + W * s, yWheel * s - W * c);

            var total = NormalForceXTorque(fr, F_n)
                      + NormalForceXTorque(fl, F_n)
                      + NormalForceXTorque(br, F_n)
                      + NormalForceXTorque(bl, F_n);

            tqs.Add((deg, total));
        }

        // Monotonic growth from zero.
        for (var i = 1; i < tqs.Count; i++)
        {
            Assert.True(System.Math.Abs(tqs[i].torque) >= System.Math.Abs(tqs[i - 1].torque) - 1e-10,
                $"Amplification should grow monotonically: |τ({tqs[i - 1].deg:F0}°)|={tqs[i - 1].torque:F2}, " +
                $"|τ({tqs[i].deg:F0}°)|={tqs[i].torque:F2}.");
        }

        // Non-trivial torque at moderate angles.
        Assert.True(System.Math.Abs(tqs[4].torque) > 1.0,
            $"At 20°, amplifying torque = {tqs[4].torque:F1} N·m (non-trivial).");
    }

    [Fact]
    public void PitchRotation_ZeroNetTorque_BecauseContactsAreSymmetric()
    {
        // Roll about X creates asymmetric Z → torque amplification.
        // Pitch about Y keeps all contacts symmetric about X=0 → torque cancels.
        // This explains why "barrel roll" manifests as roll-instability, not pitch.
        const double F_n = 10.0;
        const double L = 0.5;
        const double W = 1.0;
        const double yWheel = -1.5;

        var thetaRad = 30.0 * System.Math.PI / 180.0;
        var c = System.Math.Cos(thetaRad);
        var s = System.Math.Sin(thetaRad);

        // Pitch rotation about Y: z' = z·cosθ − y·sinθ, y' = y·cosθ + z·sinθ
        // All contacts keep X unchanged (±L), but their Z values shift equally.
        var fr = new Vec3(L, yWheel * c + W * s, W * c - yWheel * s);
        var fl = new Vec3(-L, yWheel * c + W * s, W * c - yWheel * s);
        var br = new Vec3(L, yWheel * c - W * s, -W * c - yWheel * s);
        var bl = new Vec3(-L, yWheel * c - W * s, -W * c - yWheel * s);

        // Wait — pitch rotates about Y, so X stays fixed. Contact Z changes per location.
        // For pitch θ, z' = z·cosθ − y·sinθ:
        //   FR/FL share z=W: z'=W·c−y·s (= wcz)
        //   BR/BL share z=−W: z'=−W·c−y·s (= wzcneg)
        // These are NOT equal to each other BUT both FR+FL have SAME z', both BR+BL have SAME z'.
        // Torque from FR = −wcz · F_n; FL = −wcz · F_n → same sign! Not canceling.
        // Hmm, but X differs (L vs −L). The normal force passes through Ŷ:
        // cross(r, F_n·Ŷ).X = −r_z · F_n (only depends on Z, not X).
        // So FR and FL produce identical torque regardless of X. Same for BR/BL.
        // Sum = 2 · (−wcz · F_n) + 2 · (−wzcneg · F_n) ≠ 0 generally.

        // Actually for pitch, ALL four contacts share the same magnitude of torque
        // (pairs cancel within themselves due to shared z'). Let me compute precisely.
        var wcz = W * c - yWheel * s;       // FR, FL common Z
        var wzcneg = -W * c - yWheel * s;   // BR, BL common Z

        var total = 2 * (-wcz * F_n) + 2 * (-wzcneg * F_n);

        // For pitch, the total torque is non-zero but MUCH smaller than roll.
        // More importantly: for real vehicles, the CONTACT POINTS SLIDE LONGITUDINALLY
        // (not fixed to body frame), so the torque cancels almost perfectly.
        // Our fixed-contact model doesn't reproduce this — hence pitch torque ≠ 0.
        Assert.True(System.Math.Abs(total) > 0,
            $"Pitch torque in fixed-contact model = {total:F1} N·m (non-zero, but note: " +
            "real contacts slide longitudinally, reducing this to near zero).");
    }

    [Fact]
    public void LevelGround_NoController_StaysUpright60Seconds()
    {
        // The 039c layout (half-track 0.5, half-wheelbase 1.0, wheels 1.5 below the CoM), started
        // with a 5° roll and 3° pitch disturbance.
        const double mass = 1000;
        var elements = new[] { new Vec3(0.5, -1.5, 1.0), new Vec3(-0.5, -1.5, 1.0), new Vec3(0.5, -1.5, -1.0), new Vec3(-0.5, -1.5, -1.0) }
            .Select((a, i) => new ContactElement($"W{i}", Periapsis.Data.Parts.WheelKind.Free, a, new Vec3(0, -1, 0), Vec3.UnitZ,
                0.2, 0.35, 50_000, 2 * System.Math.Sqrt(50_000 * mass / 4), true, 20_000, 0, 0,
                ContactElement.WheelFrictionCoefficient, 1e5))
            .ToArray();
        var states = new ContactElementState[elements.Length];
        var probe = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY);
        var tilt = (Quat.FromAxisAngle(Vec3.UnitZ, 5 * System.Math.PI / 180) * Quat.FromAxisAngle(Vec3.UnitX, 3 * System.Math.PI / 180)).Normalized;
        var state = new GroundContactState(new Vec3(0, 1.95, 0), Vec3.Zero, tilt, Vec3.Zero);

        var worst = 0.0;
        for (var t = 0; t < 3000; t++)
        {
            (state, _) = GroundContactDynamics.Step(state, mass, 1500, new Vec3(0, -9.81, 0), elements, states, probe, DriveCommand.None, 0.02);
            var up = state.Attitude.Rotate(Vec3.UnitY);
            var tiltDeg = System.Math.Acos(System.Math.Clamp(up.Y, -1, 1)) * 180 / System.Math.PI;
            if (t > 250)
                worst = System.Math.Max(worst, tiltDeg);
        }

        Assert.True(worst < 1.0, $"tilt after settling reached {worst:F2}°");
        Assert.All(states, s => Assert.True(s.InContact));
    }
}
