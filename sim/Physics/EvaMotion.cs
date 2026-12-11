// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Physics;

/// <summary>
/// What the person outside is asked to do this step (plan 071b). Ground: <see cref="Forward"/> walks
/// along the facing direction, <see cref="Turn"/> turns about local up. Free flight: the three
/// translation axes fire the jetpack in the person's own frame (+X right, +Y up, +Z facing), and
/// <see cref="Pitch"/>/<see cref="Turn"/>/<see cref="Roll"/> rotate them (positive: right, right turn, right-hand side down; plan 358 made the right and the turn match the ground's). On the ground <see cref="Right"/> strafes and <see cref="Jump"/> (held; plan 358) is the jump key, and
/// <see cref="Up"/> is the jetpack's lift. All inputs in [-1, 1]. <see cref="Run"/> (plan 395) is 0 for a walk, else the multiplier on the forward speed (the session sets it while the run key is held with the pack off).
/// Plan 2304: with <see cref="AlongCamera"/> set, the ground walk is camera-relative: <see cref="Forward"/> walks away from the camera (+1) or toward it (-1) and <see cref="Across"/>
/// walks right (+1) or left (-1) on the screen; the person turns to face the walk (<see cref="EvaMotion.WalkAlongCamera"/> turns it into the person's own <see cref="Forward"/> and <see cref="Turn"/>).
/// <see cref="Turn"/> is then the converted turn, not a key.
/// </summary>
public readonly record struct EvaInput(
    double Forward = 0,
    double Turn = 0,
    double Right = 0,
    double Up = 0,
    double Pitch = 0,
    double Roll = 0,
    double Jump = 0,
    double Run = 0,
    bool AlongCamera = false,
    double Across = 0)
{
    /// <summary>Nothing pressed.</summary>
    public static EvaInput None => default;
}

/// <summary>
/// The person outside as a point mass with a facing (plan 071b). Pure; the session owns frames.
/// <b>Every constant here is our own tuning choice [H]</b> except the propellant density, read from the
/// resource definition (<c>EVA Propellant</c>, 0.005 t per unit, <c>docs/09</c> resource table).
/// </summary>
/// <remarks>
/// Two modes, two frames, because they need different ones:
/// <list type="bullet">
///   <item><description><b>Ground</b> works in the body-fixed (rotating) frame, where the ground is still:
///   the person is held at <see cref="RadiusMetres"/> above the contact point (plan 065's rule: the lowest
///   point rests on the surface) and moved in the local tangent plane. Coriolis is neglected at walking
///   speed.</description></item>
///   <item><description><b>Free flight</b> works in the inertial frame, where orbital motion is exact:
///   gravity <c>-mu r / |r|^3</c>, jetpack thrust and a small point drag.</description></item>
/// </list>
/// </remarks>
public static class EvaMotion
{
    /// <summary>
    /// Mass without propellant, kg: the install's <c>perCommandSeatReduction</c> (0.094 t, "the kerbal, parachute and jetpack", <c>Physics.cfg</c>), the weight the
    /// originals give a person outside (KIS's window reads 94.0 kg, plan 2236). Was 90 kg [H] before plan 2236. The propellant is on top of it.
    /// </summary>
    public const double DryMassKg = 94.0;

    /// <summary>Collision and ground-clearance radius, m. [H]</summary>
    public const double RadiusMetres = 0.35;

    /// <summary>Walking speed on flat ground, m/s. [H] (plan 007's surface character used 5; a suited person is slower.)</summary>
    public const double WalkSpeedMetresPerSecond = 2.0;

    /// <summary>Run speed over walk speed when the install's person part is unread: its <c>runSpeed 2.2</c> over <c>walkSpeed 0.8</c> (plan 395). [P]</summary>
    public const double DefaultRunRatio = 2.2 / 0.8;

    /// <summary>Turn rate on the ground, rad/s. [H]</summary>
    public const double TurnRateRadiansPerSecond = 2.0;

    /// <summary>Steepest ground the person can stand on; steeper, they slide. [H] (plan 007's 45 degrees.)</summary>
    public const double SlopeLimitDegrees = 45.0;

    /// <summary>Landing speed along the ground normal above which the person is killed, m/s. [H]</summary>
    public const double CrashSpeedMetresPerSecond = 12.0;

    /// <summary>
    /// The jetpack's linear power, the install's value for the person part (plan 358, <c>linPower</c> of the person's module in <c>Prebuilt/kerbalEVA.cfg</c>). [P] Its unit is not stated;
    /// it is read as the acceleration at full input on one axis with a full tank, m/s^2 (which is just short of the home body's gravity, as the original's pack barely lifts there).
    /// </summary>
    public const double JetpackLinearPower = 8.63;

    /// <summary>Jetpack thrust at full input on one axis, N: <see cref="JetpackLinearPower"/> times the mass with a full tank. [P]</summary>
    public const double JetpackThrustNewtons = JetpackLinearPower * (DryMassKg + PropellantCapacityUnits * PropellantKgPerUnit);

    /// <summary>Propellant use at full input on one axis, units/s. [C] (the install's <c>PropellantConsumption</c> of the person part, plan 358.)</summary>
    public const double PropellantUnitsPerSecond = 0.025;

    /// <summary>The install's <c>maxJumpForce</c> of the person part, plan 358. [C] The value; how the original turns it into a speed is [H] (<see cref="JumpSpeedMetresPerSecond"/>).</summary>
    public const double MaxJumpForce = 10.0;

    /// <summary>
    /// The impulse of a jump, N s (plan 388): <see cref="MaxJumpForce"/> times a fixed time, scaled so a person with a full tank leaves the ground at 4.9 m/s, which is what plan 358 gave
    /// on the home body (a 1.2 m hop there). It does not depend on the body: gravity only decides how long and how high the same push carries. [H] (the cfg gives the force number, not how
    /// the original turns it into a push).
    /// </summary>
    public const double JumpImpulseNewtonSeconds = MaxJumpForce * 0.05 * 9.80665 * (DryMassKg + PropellantCapacityUnits * PropellantKgPerUnit);

    /// <summary>Sideways speed on the ground at full input, m/s. [P] The install's strafe speed (0.5) over its walk speed (0.8) times this walk speed.</summary>
    public const double StrafeSpeedMetresPerSecond = WalkSpeedMetresPerSecond * 0.5 / 0.8;

    /// <summary>Propellant carried when going outside, units. [H]</summary>
    public const double PropellantCapacityUnits = 5.0;

    /// <summary><c>EVA Propellant</c> density, kg per unit. [C] (0.005 t, the resource definition.)</summary>
    public const double PropellantKgPerUnit = 5.0;

    /// <summary>Rotation rate at full input in free flight, rad/s. [H]</summary>
    public const double FreeRotationRadiansPerSecond = 1.0;

    /// <summary>Drag area x Cd for the point drag, m^2. [H]</summary>
    public const double DragAreaSquareMetres = 0.6;

    /// <summary>Longest internal integration step, s. [H]</summary>
    public const double MaxSubstepSeconds = 0.02;

    /// <summary>The speed a jump adds along up for a person of <paramref name="massKg"/>: the fixed impulse over their mass, the same on every body (plan 388). [H]</summary>
    public static double JumpSpeedMetresPerSecond(double massKg) => JumpImpulseNewtonSeconds / System.Math.Max(massKg, 1.0);

    /// <summary>Total mass with <paramref name="propellantUnits"/> aboard, kg.</summary>
    public static double MassKg(double propellantUnits) => DryMassKg + System.Math.Max(propellantUnits, 0) * PropellantKgPerUnit;

    /// <summary>Result of a ground step.</summary>
    /// <param name="Position">Body-fixed position (m).</param>
    /// <param name="Velocity">Body-fixed (ground-relative) velocity (m/s).</param>
    /// <param name="Attitude">Body-fixed attitude; +Z is the facing direction, +Y the person's up.</param>
    /// <param name="Sliding">The slope exceeded <see cref="SlopeLimitDegrees"/>.</param>
    public readonly record struct GroundStep(Vec3 Position, Vec3 Velocity, Quat Attitude, bool Sliding);

    /// <summary>
    /// One ground step in the body-fixed frame. The person stands on the surface point
    /// <paramref name="groundPoint"/> with outward <paramref name="groundNormal"/>; they are held at
    /// <see cref="RadiusMetres"/> above it, turned by <see cref="EvaInput.Turn"/> about the normal and
    /// walked along their facing projected into the ground plane. On a slope steeper than
    /// <see cref="SlopeLimitDegrees"/> they slide downhill under the tangential part of gravity instead.
    /// </summary>
    public static GroundStep StepGround(Vec3 position, Vec3 velocity, Quat attitude, Vec3 groundPoint, Vec3 groundNormal,
        Vec3 gravity, EvaInput input, double deltaTime)
    {
        var n = groundNormal.Normalized;
        var radialUp = position.Normalized;
        var slope = System.Math.Acos(System.Math.Clamp(Vec3.Dot(n, radialUp), -1, 1)) * 180 / System.Math.PI;

        // Stand up along the normal, then turn about it.
        attitude = AlignUp(attitude, n);
        if (input.Turn != 0)
            attitude = (Quat.FromAxisAngle(n, -System.Math.Clamp(input.Turn, -1, 1) * TurnRateRadiansPerSecond * deltaTime) * attitude).Normalized;

        Vec3 tangentVelocity;
        var sliding = slope > SlopeLimitDegrees;
        if (sliding)
        {
            var along = velocity - n * Vec3.Dot(velocity, n);
            var g = gravity - n * Vec3.Dot(gravity, n);
            tangentVelocity = along + g * deltaTime;
        }
        else
        {
            var facing = attitude.Rotate(Vec3.UnitZ);
            facing = (facing - n * Vec3.Dot(facing, n)).Normalized;
            // Plan 358: A/D strafe. The person's right hand is facing x up (their body +X is their left: the body frame is right-handed with +Z ahead and +Y up).
            // Both keys at once never exceed the walk speed.
            var right = Vec3.Cross(facing, n).Normalized;
            // Plan 395: running multiplies the forward speed only (walking back and strafing keep their speeds).
            var run = input.Forward > 0 && input.Run > 1.0 ? input.Run : 1.0;
            var limit = WalkSpeedMetresPerSecond * run;
            tangentVelocity = facing * (System.Math.Clamp(input.Forward, -1, 1) * WalkSpeedMetresPerSecond * run)
                + right * (System.Math.Clamp(input.Right, -1, 1) * StrafeSpeedMetresPerSecond);
            if (tangentVelocity.Magnitude > limit)
                tangentVelocity = tangentVelocity.Normalized * limit;
        }

        var moved = position + tangentVelocity * deltaTime;
        // Hold at the clearance above the plane through the contact point.
        var height = Vec3.Dot(moved - groundPoint, n);
        moved += n * (RadiusMetres - height);
        return new GroundStep(moved, tangentVelocity, attitude, sliding);
    }

    /// <summary>Plan 2304: the error off the walk direction at which a camera-relative walk turns at full rate, rad. Smaller errors turn proportionally slower. [H]</summary>
    public const double CameraWalkFullTurnRadians = 0.5;

    /// <summary>Plan 2304: the angle off the walk line within which the person walks at full speed; further off, they turn in place. [H]</summary>
    public const double CameraWalkAlignRadians = 0.1;

    /// <summary>
    /// Plan 2304: a camera-relative ground walk, as the person's own input for <see cref="StepGround"/>. The walk direction is the camera's forward and right on the ground
    /// (<paramref name="cameraForward"/> projected onto the ground plane at <paramref name="groundNormal"/>; right is forward x up, the person's own right too), combined by
    /// <see cref="EvaInput.Forward"/> (away from the camera) and <see cref="EvaInput.Across"/> (right on the screen); the diagonals are normalised. The person turns about the
    /// normal toward it, at a rate proportional to the error (full at <see cref="CameraWalkFullTurnRadians"/>), and walks only once within
    /// <see cref="CameraWalkAlignRadians"/> of it, so they turn in place before walking back toward the camera. With no camera direction the facing stands in for it. <see cref="EvaInput.Right"/> (the Q/E strafe), the run and the jump are kept.
    /// An input that is not camera-relative, or no walk keys at all, comes back with the walk cleared and the flag off.
    /// </summary>
    public static EvaInput WalkAlongCamera(EvaInput input, Quat attitude, Vec3 groundNormal, Vec3? cameraForward)
    {
        if (!input.AlongCamera)
            return input;
        var n = groundNormal.Normalized;
        var facing = TangentPart(attitude.Rotate(Vec3.UnitZ), n);
        var look = cameraForward is { } cam ? TangentPart(cam, n) : facing;
        if (look.Magnitude < 1e-9)
            look = facing;
        var keysOnly = input with { AlongCamera = false, Forward = 0, Turn = 0, Across = 0 };
        if (look.Magnitude < 1e-9 || facing.Magnitude < 1e-9)
            return keysOnly;
        look = look.Normalized;
        var right = Vec3.Cross(look, n).Normalized;
        var walk = look * input.Forward + right * input.Across;
        if (walk.Magnitude < 1e-9)
            return keysOnly;
        var target = walk.Normalized;
        facing = facing.Normalized;
        // The angle from the facing to the walk, positive about the normal (right-hand): StepGround turns by -Turn about the normal, so the turn is minus the error.
        var error = System.Math.Atan2(Vec3.Dot(Vec3.Cross(facing, target), n), Vec3.Dot(facing, target));
        var turn = System.Math.Clamp(-error / CameraWalkFullTurnRadians, -1, 1);
        // Plan 2304: no walk until the person is nearly on the line (within CameraWalkAlignRadians), so a turn-around is a turn in place. A cosine ramp
        // walked them about a metre along the new heading while still 60 to 90 degrees off it (the roof harness's truss ran out under them).
        var aligned = System.Math.Clamp((System.Math.Cos(error) - System.Math.Cos(CameraWalkAlignRadians)) / (1 - System.Math.Cos(CameraWalkAlignRadians)), 0, 1);
        var speed = System.Math.Min(walk.Magnitude, 1.0) * aligned;
        return keysOnly with { Forward = speed, Turn = turn };
    }

    private static Vec3 TangentPart(Vec3 v, Vec3 n) => v - n * Vec3.Dot(v, n);

    /// <summary>Plan 411: forward swim speed, m/s. A person in a suit swims slowly. [H]</summary>
    public const double SwimSpeedMetresPerSecond = 1.0;

    /// <summary>Plan 411: sideways swim speed, m/s. [H]</summary>
    public const double SwimStrafeMetresPerSecond = 0.6;

    /// <summary>Plan 411: turn rate while swimming, rad/s. [H]</summary>
    public const double SwimTurnRateRadiansPerSecond = 1.2;

    /// <summary>Plan 411: how far under the water surface the person's centre floats: the water line is at about chest height. [H]</summary>
    public const double SwimCentreBelowSurfaceMetres = 0.2;

    /// <summary>
    /// Plan 411: one swimming step in the body-fixed frame: the person floats upright with their centre <see cref="SwimCentreBelowSurfaceMetres"/> under the
    /// water surface (radius <paramref name="surfaceRadius"/> from the body's centre), turns about the up axis and swims along their facing at
    /// <see cref="SwimSpeedMetresPerSecond"/> (strafing at <see cref="SwimStrafeMetresPerSecond"/>), the sum never faster than the forward speed.
    /// </summary>
    public static GroundStep StepSwim(Vec3 position, Quat attitude, double surfaceRadius, EvaInput input, double deltaTime)
    {
        var n = position.Normalized;
        attitude = AlignUp(attitude, n);
        if (input.Turn != 0)
            attitude = (Quat.FromAxisAngle(n, -System.Math.Clamp(input.Turn, -1, 1) * SwimTurnRateRadiansPerSecond * deltaTime) * attitude).Normalized;
        var facing = attitude.Rotate(Vec3.UnitZ);
        facing = (facing - n * Vec3.Dot(facing, n)).Normalized;
        var right = Vec3.Cross(facing, n).Normalized;
        var velocity = facing * (System.Math.Clamp(input.Forward, -1, 1) * SwimSpeedMetresPerSecond)
            + right * (System.Math.Clamp(input.Right, -1, 1) * SwimStrafeMetresPerSecond);
        if (velocity.Magnitude > SwimSpeedMetresPerSecond)
            velocity = velocity.Normalized * SwimSpeedMetresPerSecond;
        var moved = position + velocity * deltaTime;
        moved = moved.Normalized * (surfaceRadius - SwimCentreBelowSurfaceMetres);
        return new GroundStep(moved, velocity, attitude, false);
    }

    /// <summary>Result of a free-flight step.</summary>
    public readonly record struct FreeStep(Vec3 Position, Vec3 Velocity, Quat Attitude, double PropellantUnits, double PropellantUsedUnits);

    /// <summary>
    /// One free-flight step in the inertial frame: gravity of a body of <paramref name="mu"/> at the
    /// origin, jetpack thrust along the person's own axes (consuming propellant; none when empty),
    /// rotation by the rotation inputs, and a point drag against <paramref name="airVelocity"/> with
    /// <paramref name="density"/>. Semi-implicit Euler in substeps of at most <see cref="MaxSubstepSeconds"/>.
    /// </summary>
    /// <param name="canopyForce">
    /// Plan 196: the force (N, inertial frame) of an open canopy, given the velocity relative to the air. Called once per substep.
    /// A canopy's drag grows with the square of the speed, so an explicit step can overshoot at the moment it opens: the
    /// velocity change it makes in one substep is limited to the relative speed, so the canopy can stop the person but never
    /// push them back through the air.
    /// </param>
    public static FreeStep StepFree(Vec3 position, Vec3 velocity, Quat attitude, double propellantUnits, double mu,
        EvaInput input, double deltaTime, double density = 0, Vec3 airVelocity = default, Func<Vec3, Vec3>? canopyForce = null)
    {
        var used = 0.0;
        if (deltaTime <= 0)
            return new FreeStep(position, velocity, attitude, propellantUnits, 0);
        var substeps = (int)System.Math.Ceiling(deltaTime / MaxSubstepSeconds - 1e-9);
        var h = deltaTime / substeps;
        // Plan 358: the body frame is right-handed with +Z ahead and +Y up, so +X is the person's left: a right input pushes along -X (it pushed left before).
        var thrustLocal = new Vec3(-System.Math.Clamp(input.Right, -1, 1), System.Math.Clamp(input.Up, -1, 1), System.Math.Clamp(input.Forward, -1, 1));
        var throttle = System.Math.Abs(thrustLocal.X) + System.Math.Abs(thrustLocal.Y) + System.Math.Abs(thrustLocal.Z);
        for (var s = 0; s < substeps; s++)
        {
            var r = position.Magnitude;
            var acceleration = r > 0 ? position * (-mu / (r * r * r)) : Vec3.Zero;
            var mass = MassKg(propellantUnits);
            if (throttle > 0 && propellantUnits > 0)
            {
                var want = PropellantUnitsPerSecond * throttle * h;
                var fraction = System.Math.Min(1.0, propellantUnits / want);
                acceleration += attitude.Rotate(thrustLocal) * (JetpackThrustNewtons * fraction / mass);
                propellantUnits -= want * fraction;
                used += want * fraction;
            }
            if (density > 0)
            {
                var vRel = velocity - airVelocity;
                acceleration += vRel * (-0.5 * density * vRel.Magnitude * DragAreaSquareMetres / mass);
            }
            // The canopy is evaluated at the velocity this substep starts with, like every other force, so a steady descent is a fixed point of the
            // step (evaluating it after gravity had been added biased the settled speed low by about g*h, 7% at 2 m/s).
            var canopyDv = Vec3.Zero;
            if (canopyForce is not null)
            {
                var vRel = velocity - airVelocity;
                var speed = vRel.Magnitude;
                if (speed > 0)
                {
                    canopyDv = canopyForce(vRel) * (h / mass);
                    var dvMagnitude = canopyDv.Magnitude;
                    if (dvMagnitude > speed)
                        canopyDv *= speed / dvMagnitude;
                }
            }
            velocity += acceleration * h + canopyDv;
            position += velocity * h;

            // Plan 358: a positive turn is a right turn on the ground (a rotation about up by a negative angle), so in the air it is one too.
            var spin = new Vec3(System.Math.Clamp(input.Pitch, -1, 1), -System.Math.Clamp(input.Turn, -1, 1), System.Math.Clamp(input.Roll, -1, 1));
            if (spin.SqrMagnitude > 0)
            {
                var axis = attitude.Rotate(spin.Normalized);
                attitude = (Quat.FromAxisAngle(axis, spin.Magnitude * FreeRotationRadiansPerSecond * h) * attitude).Normalized;
            }
        }
        return new FreeStep(position, velocity, attitude, System.Math.Max(propellantUnits, 0), used);
    }

    /// <summary>Rotate <paramref name="attitude"/> the least amount that puts its +Y along <paramref name="up"/>.</summary>
    public static Quat AlignUp(Quat attitude, Vec3 up)
    {
        var current = attitude.Rotate(Vec3.UnitY);
        var axis = Vec3.Cross(current, up);
        var dot = System.Math.Clamp(Vec3.Dot(current, up), -1, 1);
        if (axis.SqrMagnitude < 1e-18)
            return dot > 0 ? attitude : (Quat.FromAxisAngle(attitude.Rotate(Vec3.UnitX), System.Math.PI) * attitude).Normalized;
        return (Quat.FromAxisAngle(axis.Normalized, System.Math.Acos(dot)) * attitude).Normalized;
    }
}
